using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Base;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

namespace DancingGoat.DemoData;

/// <summary>
/// Content locking for the publishing calendar "Only locked items" e2e test: turns the content locking setting on
/// and locks one reusable item changed around today (as the administrator), then restores both.
/// The setting is not in <c>App_Data/CIRepository</c> (settings keys are excluded), so the test sets it at runtime.
/// </summary>
public sealed class DemoDataContentLockService
{
    /// <summary>Kentico's content locking settings key (<c>ContentLockingSettingsConstants.ENABLE_CONTENT_LOCKING_SETTING_KEY</c>, internal).</summary>
    public const string CONTENT_LOCKING_SETTING_KEY = "CMSEnableContentLocking";

    private const string ADMINISTRATOR_USER_NAME = "administrator";

    /// <summary>Candidates tried until one locks (the version status can prevent locking).</summary>
    private const int MAX_CANDIDATES = 20;

    private static readonly SemaphoreSlim fixtureLock = new(1, 1);

    private readonly IInfoProvider<SettingsKeyInfo> settingsKeyProvider;
    private readonly IInfoProvider<UserInfo> userProvider;
    private readonly IContentItemManagerFactory contentItemManagerFactory;


    public DemoDataContentLockService(
        IInfoProvider<SettingsKeyInfo> settingsKeyProvider,
        IInfoProvider<UserInfo> userProvider,
        IContentItemManagerFactory contentItemManagerFactory)
    {
        this.settingsKeyProvider = settingsKeyProvider;
        this.userProvider = userProvider;
        this.contentItemManagerFactory = contentItemManagerFactory;
    }


    /// <summary>
    /// Turns content locking on and locks the most recently changed reusable item that is not published (so it shows
    /// in the calendar around today). Returns the previous setting value for <see cref="Restore"/>.
    /// </summary>
    public async Task<DemoDataContentLockSummary> Lock(CancellationToken cancellationToken)
    {
        await fixtureLock.WaitAsync(cancellationToken);
        try
        {
            bool previous = SetContentLocking(true);
            var manager = contentItemManagerFactory.Create(await GetAdministratorUserId(cancellationToken));

            foreach (var candidate in await FindCandidates(cancellationToken))
            {
                if (await manager.TryLock(candidate.ContentItemId, candidate.LanguageName, cancellationToken))
                {
                    ClearCaches();

                    return new DemoDataContentLockSummary
                    {
                        PreviousSettingEnabled = previous,
                        ContentItemId = candidate.ContentItemId,
                        LanguageName = candidate.LanguageName,
                        Title = candidate.Title,
                    };
                }
            }

            SetContentLocking(previous);
            throw new InvalidOperationException("No reusable item could be locked. Refresh the demo data first.");
        }
        finally
        {
            fixtureLock.Release();
        }
    }


    /// <summary>Unlocks the item <see cref="Lock"/> locked and sets content locking back to <paramref name="settingEnabled"/>.</summary>
    public async Task Restore(int contentItemId, string languageName, bool settingEnabled, CancellationToken cancellationToken)
    {
        await fixtureLock.WaitAsync(cancellationToken);
        try
        {
            if (contentItemId > 0 && !string.IsNullOrEmpty(languageName))
            {
                // Unlocking needs the setting on
                SetContentLocking(true);
                var manager = contentItemManagerFactory.Create(await GetAdministratorUserId(cancellationToken));
                await manager.TryUnlock(contentItemId, languageName, cancellationToken);
            }

            SetContentLocking(settingEnabled);
            ClearCaches();
        }
        finally
        {
            fixtureLock.Release();
        }
    }


    /// <summary>Sets the global setting; returns the previous value.</summary>
    private bool SetContentLocking(bool enabled)
    {
        var key = settingsKeyProvider.Get()
            .WhereEquals(nameof(SettingsKeyInfo.KeyName), CONTENT_LOCKING_SETTING_KEY)
            .FirstOrDefault()
            ?? throw new InvalidOperationException($"Settings key '{CONTENT_LOCKING_SETTING_KEY}' not found.");

        bool previous = ValidationHelper.GetBoolean(key.KeyValue, false);
        if (previous != enabled)
        {
            using (new CMSActionContext { ContinuousIntegrationAllowObjectSerialization = false })
            {
                key.KeyValue = enabled.ToString();
                settingsKeyProvider.Set(key);
            }
        }

        return previous;
    }


    private static void ClearCaches()
    {
        ProviderHelper.ClearHashtables(SettingsKeyInfo.OBJECT_TYPE, true);
        CacheHelper.ClearCache();
    }


    private async Task<int> GetAdministratorUserId(CancellationToken cancellationToken) =>
        (await userProvider.Get()
            .WhereEquals(nameof(UserInfo.UserName), ADMINISTRATOR_USER_NAME)
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).Single().UserID;


    private static async Task<IReadOnlyList<(int ContentItemId, string LanguageName, string Title)>> FindCandidates(CancellationToken cancellationToken)
    {
        string query = $"""
            SELECT TOP {MAX_CANDIDATES} ci.ContentItemID, cl.ContentLanguageName, lm.ContentItemLanguageMetadataDisplayName
            FROM CMS_ContentItemLanguageMetadata lm
            INNER JOIN CMS_ContentItem ci
                ON ci.ContentItemID = lm.ContentItemLanguageMetadataContentItemID
            INNER JOIN CMS_ContentLanguage cl
                ON cl.ContentLanguageID = lm.ContentItemLanguageMetadataContentLanguageID
            WHERE ci.ContentItemIsReusable = 1
                AND lm.ContentItemLanguageMetadataLockedByUserID IS NULL
                AND lm.ContentItemLanguageMetadataLatestVersionStatus NOT IN (@Published, @Unpublished)
                AND lm.ContentItemLanguageMetadataScheduledPublishWhen IS NULL
                AND lm.ContentItemLanguageMetadataScheduledUnpublishWhen IS NULL
                AND lm.ContentItemLanguageMetadataModifiedWhen <= GETDATE()
            ORDER BY lm.ContentItemLanguageMetadataModifiedWhen DESC, lm.ContentItemLanguageMetadataID
            """;

        var parameters = new QueryDataParameters
        {
            { "@Published", (int)VersionStatus.Published },
            { "@Unpublished", (int)VersionStatus.Unpublished },
        };

        await using var reader = await ConnectionHelper.ExecuteReaderAsync(query, parameters, QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var candidates = new List<(int, string, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            candidates.Add((reader.GetInt32(0), reader.GetString(1), reader.GetString(2)));
        }

        return candidates;
    }
}


/// <summary>The locked item and the setting value to restore.</summary>
public sealed class DemoDataContentLockSummary
{
    public bool PreviousSettingEnabled { get; init; }
    public int ContentItemId { get; init; }
    public string LanguageName { get; init; }
    public string Title { get; init; }
}
