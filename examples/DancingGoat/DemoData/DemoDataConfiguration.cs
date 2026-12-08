using System;
using System.Net;
using System.Threading;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DancingGoat.DemoData;

/// <summary>
/// Registers the demo data refresh endpoint (<see cref="DemoDataRefreshService"/>) and the restricted e2e user endpoints
/// (<see cref="DemoDataRestrictedUserService"/>) and the content lock endpoints (<see cref="DemoDataContentLockService"/>)
/// in the Development and CI environments.
/// Called by 'scripts/Update-DemoData.ps1', the Aspire "Refresh demo data" command, and the e2e global setup.
/// </summary>
public static class DemoDataConfiguration
{
    /// <summary>POST: refreshes the demo data and returns a <see cref="DemoDataRefreshSummary"/> as JSON.</summary>
    public const string ROUTE = "/api/demo-data/refresh";

    /// <summary>POST: creates or resets the restricted e2e user (<see cref="DemoDataRestrictedUserService"/>); returns a <see cref="DemoDataRestrictedUserSummary"/> as JSON.</summary>
    public const string RESTRICTED_USER_ROUTE = "/api/demo-data/restricted-user";

    /// <summary>POST (enabled): grants or takes away the restricted e2e role page <c>Update</c> on the website channel root.</summary>
    public const string RESTRICTED_USER_PAGE_UPDATE_ROUTE = "/api/demo-data/restricted-user/page-update";

    /// <summary>POST: turns content locking on and locks one reusable item (<see cref="DemoDataContentLockService"/>); returns a <see cref="DemoDataContentLockSummary"/> as JSON.</summary>
    public const string CONTENT_LOCK_ROUTE = "/api/demo-data/content-lock";

    /// <summary>POST (contentItemId, languageName, settingEnabled): unlocks the item and restores the content locking setting.</summary>
    public const string CONTENT_LOCK_RESTORE_ROUTE = "/api/demo-data/content-lock/restore";

    /// <summary>
    /// Required request header (any value). Browsers cannot send it cross-origin without a CORS preflight,
    /// so pages on other sites cannot trigger the refresh.
    /// </summary>
    public const string HEADER_NAME = "X-Demo-Data-Refresh";

    private const string CI_ENVIRONMENT = "CI";


    /// <summary>
    /// Registers the refresh service in the Development and CI environments.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    public static void AddDancingGoatDemoData(this WebApplicationBuilder builder)
    {
        if (IsEnabled(builder.Environment))
        {
            builder.Services.AddTransient<DemoDataRefreshService>();
            builder.Services.AddTransient<DemoDataRestrictedUserService>();
            builder.Services.AddTransient<DemoDataContentLockService>();
        }
    }


    /// <summary>
    /// Maps the refresh endpoint in the Development and CI environments. Accepts loopback requests only.
    /// </summary>
    /// <param name="app">The web application.</param>
    public static void MapDancingGoatDemoData(this WebApplication app)
    {
        if (!IsEnabled(app.Environment))
        {
            return;
        }

        // Optional "today" (yyyy-MM-dd, today or later) shifts the layout, e.g. to check that a later run resets the previous one
        app.MapPost(ROUTE, async (HttpContext context, DateOnly? today, DemoDataRefreshService service, ILogger<DemoDataRefreshService> logger) =>
        {
            if (!IsLoopback(context) || !context.Request.Headers.ContainsKey(HEADER_NAME))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                // Not canceled with the request: a half-applied refresh would leave mixed states until the next run
                return Results.Json(await service.Refresh(today?.ToDateTime(TimeOnly.MinValue), CancellationToken.None));
            }
            catch (ArgumentOutOfRangeException exception)
            {
                return Results.Problem(exception.Message, statusCode: StatusCodes.Status400BadRequest, title: "Invalid demo data refresh request");
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Demo data refresh failed.");

                return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError, title: "Demo data refresh failed");
            }
        });

        MapRestrictedUser(app);
        MapContentLock(app);
    }


    private static void MapContentLock(WebApplication app)
    {
        app.MapPost(CONTENT_LOCK_ROUTE, async (HttpContext context, DemoDataContentLockService service, ILogger<DemoDataContentLockService> logger) =>
        {
            if (!IsLoopback(context) || !context.Request.Headers.ContainsKey(HEADER_NAME))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                return Results.Json(await service.Lock(CancellationToken.None));
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Content lock setup failed.");

                return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError, title: "Content lock setup failed");
            }
        });

        app.MapPost(CONTENT_LOCK_RESTORE_ROUTE, async (HttpContext context, int contentItemId, string languageName, bool settingEnabled,
            DemoDataContentLockService service, ILogger<DemoDataContentLockService> logger) =>
        {
            if (!IsLoopback(context) || !context.Request.Headers.ContainsKey(HEADER_NAME))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                await service.Restore(contentItemId, languageName, settingEnabled, CancellationToken.None);

                return Results.Ok();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Content lock restore failed.");

                return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError, title: "Content lock restore failed");
            }
        });
    }


    private static void MapRestrictedUser(WebApplication app)
    {
        app.MapPost(RESTRICTED_USER_ROUTE, async (HttpContext context, DemoDataRestrictedUserService service, ILogger<DemoDataRestrictedUserService> logger) =>
        {
            if (!IsLoopback(context) || !context.Request.Headers.ContainsKey(HEADER_NAME))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                return Results.Json(await service.Setup(CancellationToken.None));
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Restricted e2e user setup failed.");

                return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError, title: "Restricted e2e user setup failed");
            }
        });

        app.MapPost(RESTRICTED_USER_PAGE_UPDATE_ROUTE, async (HttpContext context, bool enabled, DemoDataRestrictedUserService service, ILogger<DemoDataRestrictedUserService> logger) =>
        {
            if (!IsLoopback(context) || !context.Request.Headers.ContainsKey(HEADER_NAME))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            try
            {
                await service.SetPageUpdate(enabled, CancellationToken.None);

                return Results.Ok();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Restricted e2e user page Update change failed.");

                return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError, title: "Restricted e2e user page Update change failed");
            }
        });
    }


    private static bool IsEnabled(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment(CI_ENVIRONMENT);


    private static bool IsLoopback(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);
}
