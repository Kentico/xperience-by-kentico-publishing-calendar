using System.Data;

using CMS.ContentWorkflowEngine;
using CMS.ContentWorkflowEngine.Internal;
using CMS.DataEngine;
using CMS.Membership;

namespace Kentico.Xperience.Labs.PublishingCalendar.Admin;

/// <summary>
/// "Waiting on my review", computed once per request: variants in a workflow step the user can work in
/// (<see cref="StepIds"/>) that the user may also update (<see cref="UpdateScope"/>, content <c>Update</c> permission).
/// </summary>
/// <remarks>
/// Steps come from Kentico's <see cref="IWorkflowStepRoleArbiter"/> (<c>.Internal</c>, unsupported API; guarded by the
/// <c>DancingGoatDatabase</c> integration tests): step roles, workflow full-control roles, and the final step (scheduled
/// publish) through the workflow's last custom step. The arbiter has no administrator bypass; administrators qualify
/// through full-control roles only, as in the admin UI. Draft steps are left out: the arbiter allows everyone there,
/// and a draft is not a review.
/// </remarks>
/// <param name="StepIds">Non-draft workflow steps the user can work in; empty matches nothing.</param>
/// <param name="UpdateScope">Items the user holds content <c>Update</c> for.</param>
internal sealed record PublishingCalendarReviewScope(IReadOnlyCollection<int> StepIds, PublishingCalendarAccessScope UpdateScope)
{
    /// <summary>Workflow steps the arbiter is asked about: every step except draft steps.</summary>
    internal const string CANDIDATE_STEPS_QUERY = """
        SELECT ContentWorkflowStepID
        FROM CMS_ContentWorkflowStep
        WHERE ContentWorkflowStepType <> @DraftWorkflowStep
        ORDER BY ContentWorkflowStepID
        """;

    /// <summary>One arbiter call per non-draft step (tens of steps; Kentico caches the step roles).</summary>
    public static async Task<PublishingCalendarReviewScope> Load(
        int userId,
        bool isAdministrator,
        IWorkflowStepRoleArbiter arbiter,
        CancellationToken cancellationToken)
    {
        var stepIds = new List<int>();
        foreach (int stepId in await LoadCandidateStepIds(cancellationToken))
        {
            if (await arbiter.CanWorkWithContentItemInStep(userId, stepId, cancellationToken))
            {
                stepIds.Add(stepId);
            }
        }

        var updateScope = isAdministrator
            ? PublishingCalendarAccessScope.AdministratorWith(SystemPermissions.UPDATE)
            : await PublishingCalendarAccessScope.Load(userId, SystemPermissions.UPDATE, cancellationToken);

        return new(stepIds, updateScope);
    }

    internal static QueryDataParameters CreateCandidateStepsParameters() => new()
    {
        { "@DraftWorkflowStep", (int)ContentWorkflowStepType.SystemDraft },
    };

    private static async Task<IReadOnlyList<int>> LoadCandidateStepIds(CancellationToken cancellationToken)
    {
        await using var reader = await ConnectionHelper.ExecuteReaderAsync(
            CANDIDATE_STEPS_QUERY, CreateCandidateStepsParameters(), QueryTypeEnum.SQLQuery, CommandBehavior.Default, cancellationToken);

        var stepIds = new List<int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            stepIds.Add(reader.GetInt32("ContentWorkflowStepID"));
        }

        return stepIds;
    }
}
