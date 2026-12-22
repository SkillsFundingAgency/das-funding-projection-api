using Microsoft.AspNetCore.Mvc;
using SFA.DAS.FundingProjection.Api.Core;
using SFA.DAS.FundingProjection.Api.Models;
using SFA.DAS.FundingProjection.Api.Models.Requests;
using SFA.DAS.FundingProjection.Api.Models.Responses;
using SFA.DAS.FundingProjection.Api.Projection;
using SFA.DAS.FundingProjection.Data.Repositories;
using System.ComponentModel.DataAnnotations;
using SFA.DAS.FundingProjection.Domain.Entities;
using SFA.DAS.FundingProjection.Domain.Enums;
using SFA.DAS.FundingProjection.Domain.Services;

namespace SFA.DAS.FundingProjection.Api.Controllers;

[ApiController]
[Route($"{RouteNames.EmployerFundingProjection}")]
public class FundingProjectionController(ILogger<FundingProjectionController> logger) : ControllerBase
{
    private const int MaxProjectionMonths = 120;
    private const int MinRequiredProjectionMonths = 12;

    [HttpPost]
    [Route($"{{accountId:long}}/{RouteElements.FundingProjection}")]
    [ProducesResponseType(typeof(EstimatesTimeline), StatusCodes.Status200OK)]
    public async Task<IResult> PostEmployerFundingProjection(
        [FromServices] IApprenticeshipPaymentSummariesRepository apprenticeshipSummariesRepository,
        [FromServices] IImportJobStateRepository importJobStateRepository,
        [FromServices] IEventService eventService,
        [FromServices] ITimelineGenerator timelineGenerator,
        [FromRoute] [Required] long accountId,
        [FromBody] [Required] PostEmployerFundingProjectionRequest request,
        CancellationToken token = default)
    {
        logger.LogInformation("Funding Projection API: Received query to get projection by accountId : {Id}", accountId);

        var job = request.TriggerRefresh
            ? await importJobStateRepository.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token)
            : await importJobStateRepository.GetJobState(accountId, JobName.ImportLearnersCost, token);

        var lastSuccessfulImportDate = job?.LastSuccessfulImportDate ?? DateTime.MinValue;
        var updatedDate = job?.UpdatedDate ?? DateTime.MinValue;

        if (lastSuccessfulImportDate == DateTime.MinValue)
        {
            await TriggerRefreshIfRequested(eventService, request, job, accountId);

            return TypedResults.Ok(new EstimatesTimeline
            {
                AccountId = accountId,
                LastSuccessfulImportDate = lastSuccessfulImportDate,
                UpdatedDate = updatedDate
            });
        }

        var startingPeriod = (request.StartPeriod ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToPeriod();
        var apprenticeshipSummaries = await apprenticeshipSummariesRepository.GetApprenticeshipPaymentSummariesAsync(accountId, token);
        var requestedMonths = Math.Clamp(request.Months, 1, MaxProjectionMonths);
        var totalNumberOfMonths = Math.Max(requestedMonths, GetTotalNumberOfMonthsInProjection(apprenticeshipSummaries));

        var timelineData = new TimelineData
        {
            AccountId = accountId,
            StartingPeriod = startingPeriod,
            OpeningBalance = request.CurrentLevyFunds,
            Months = totalNumberOfMonths,
            HistoricLevyIn = request.HistoricLevyIn,
            ApprenticeshipPaymentSummaries = apprenticeshipSummaries,
            LevyFundsInForExpiry = request.LevyFundsInForExpiry,
            PaymentFundsOutForExpiry = request.PaymentFundsOutForExpiry,
            ShortTermExpiredFunds = request.ShortTermExpiredFunds,
            LongTermExpiredFunds = request.LongTermExpiredFunds,
            CurrentPeriodLevyInReceived = request.HistoricLevyIn.Any(x => x.Period.ToPeriod() == startingPeriod),
            CurrentPeriodPayments = startingPeriod == DateOnly.FromDateTime(DateTime.UtcNow).ToPeriod()
                ? CurrentPeriodPayments.From(request.CurrentPayments)
                : null
        };
        var timeline = timelineGenerator.Create(timelineData);

        var firstCoinvestment = timeline.Projections.FirstOrDefault(c => c.CoInvestmentCosts is > 0);

        timeline.DateEstimateEntersCoinvestment = firstCoinvestment != null
            ? new DateTime(firstCoinvestment.Year, firstCoinvestment.Month, 1)
            : null;
        timeline.Projections = [.. timeline.Projections.Take(requestedMonths)];
        timeline.LastSuccessfulImportDate = lastSuccessfulImportDate;
        timeline.UpdatedDate = updatedDate;

        await TriggerRefreshIfRequested(eventService, request, job, accountId);

        return TypedResults.Ok(timeline);
    }

    [HttpGet]
    [Route($"{{accountId:long}}/{RouteElements.FundingProjection}/{RouteElements.Months}")]
    [ProducesResponseType(typeof(ProjectionMonthsResponse), StatusCodes.Status200OK)]
    public async Task<IResult> GetProjectionMonths(
        [FromServices] IApprenticeshipPaymentSummariesRepository apprenticeshipSummariesRepository,
        [FromRoute] [Required] long accountId,
        CancellationToken token = default)
    {
        logger.LogInformation("Funding Projection API: Received query to get projection months by accountId : {Id}", accountId);

        var apprenticeshipSummaries = await apprenticeshipSummariesRepository.GetApprenticeshipPaymentSummariesAsync(accountId, token);

        return TypedResults.Ok(new ProjectionMonthsResponse
        {
            Months = GetTotalNumberOfMonthsInProjection(apprenticeshipSummaries)
        });
    }

    private static int GetTotalNumberOfMonthsInProjection(List<ApprenticeshipPaymentSummaryEntity> apprenticeshipSummaries)
    {
        var lastPaymentPeriod = apprenticeshipSummaries
            .Where(x => x.CanBeProjected)
            .Max(x => (DateOnly?)x.LastPaymentPeriod);

        var startingPeriod = DateOnly.FromDateTime(DateTime.UtcNow).ToPeriod();
        var months = lastPaymentPeriod is { } last
            ? (last.Year - startingPeriod.Year) * 12 + last.Month - startingPeriod.Month + 1
            : 0;

        var numberOfMonths = Math.Clamp(months, MinRequiredProjectionMonths, MaxProjectionMonths);
        return numberOfMonths;
    }

    private static async Task TriggerRefreshIfRequested(IEventService eventService, PostEmployerFundingProjectionRequest request, ImportJobStateEntity? job, long accountId)
    {
        if (request.TriggerRefresh && job is not null)
        {
            await eventService.HandleImportLearnersCost(job.Id, accountId, job.LastSuccessfulImportDate);
        }
    }
}