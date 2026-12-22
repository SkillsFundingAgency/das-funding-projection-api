using Microsoft.AspNetCore.Http.HttpResults;
using SFA.DAS.EmployerFinance.Types.Models;
using SFA.DAS.FundingProjection.Api.Controllers;
using SFA.DAS.FundingProjection.Api.Models.Requests;
using SFA.DAS.FundingProjection.Api.Models.Responses;
using SFA.DAS.FundingProjection.Api.Projection;
using SFA.DAS.FundingProjection.Data.Repositories;
using SFA.DAS.FundingProjection.Domain.Entities;
using SFA.DAS.FundingProjection.Domain.Enums;
using SFA.DAS.FundingProjection.Domain.Services;

namespace SFA.DAS.FundingProjection.Api.UnitTests.Api.Controller.EmployerFundingProjectionControllerTests;

[TestFixture]
internal class WhenGettingEmployerFundingProjectionByAccountId
{
    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Projection_Is_Returned_Even_When_There_Is_No_Data(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        apprenticeshipSummariesRepository   
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);

        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 8,
            HistoricLevyIn = []
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result.Value.Should().NotBeNull();
        result.Value.AccountId.Should().Be(accountId);
        result.Value.LastSuccessfulImportDate.Should().Be(importJobState.LastSuccessfulImportDate);
        result!.Value!.UpdatedDate.Should().Be(importJobState.UpdatedDate);
        result.Value.TotalEstimatedCommitedCost.Should().Be(0);
        result.Value.TotalEstimatedCommitedTransferCost.Should().Be(0);
        result.Value.Projections.Should().HaveCount(request.Months);
        result.Value.DateEstimateEntersCoinvestment.Should().BeNull();
        result.Value.Projections.Should().AllSatisfy(x => {
            x.EmployerAccountId.Should().Be(accountId);
            x.ClosingBalance.Should().Be(0);
            x.LevyOutSummary.CommittedLearnerCost.Should().Be(0);
            x.LevyOutSummary.CommittedLearnerFinalPaymentCost.Should().Be(0);
            x.LevyOutSummary.CommittedTransferOut.Should().Be(0);
            x.LevyOutSummary.CommittedTransferOutFinalPaymentCost.Should().Be(0);
            x.LevyInSummary.LevyIn.Should().Be(0);
        });
        eventService.Verify(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate), Times.Once);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_An_Empty_Projection_Is_Returned_And_An_Import_Is_Triggered_When_No_Import_Has_Completed(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Frozen] Mock<ITimelineGenerator> timelineGenerator,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        importJobState.JobState = JobState.Pending;
        importJobState.LastSuccessfulImportDate = DateTime.MinValue;

        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 12,
            CurrentLevyFunds = 1000,
            HistoricLevyIn = []
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            timelineGenerator.Object,
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result!.Value.Should().NotBeNull();
        result.Value!.AccountId.Should().Be(accountId);
        result.Value.Projections.Should().BeEmpty();
        result.Value.TotalEstimatedCommitedCost.Should().Be(0);
        result.Value.TotalEstimatedCommitedTransferCost.Should().Be(0);
        result.Value.DateEstimateEntersCoinvestment.Should().BeNull();
        result.Value.LastSuccessfulImportDate.Should().Be(DateTime.MinValue);
        result.Value.UpdatedDate.Should().Be(importJobState.UpdatedDate);
        eventService.Verify(x => x.HandleImportLearnersCost(importJobState.Id, accountId, DateTime.MinValue), Times.Once);
        timelineGenerator.Verify(x => x.Create(It.IsAny<TimelineData>()), Times.Never);
        apprenticeshipSummariesRepository.Verify(x => x.GetApprenticeshipPaymentSummariesAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_An_Empty_Projection_Is_Returned_When_There_Is_No_Job_State_And_Refresh_Is_Not_Requested(
        long accountId,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Frozen] Mock<ITimelineGenerator> timelineGenerator,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        importJobStateRepository
            .Setup(x => x.GetJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync((ImportJobStateEntity?)null);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 12,
            CurrentLevyFunds = 1000,
            HistoricLevyIn = [],
            TriggerRefresh = false
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            timelineGenerator.Object,
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result!.Value.Should().NotBeNull();
        result.Value!.AccountId.Should().Be(accountId);
        result.Value.Projections.Should().BeEmpty();
        result.Value.LastSuccessfulImportDate.Should().Be(DateTime.MinValue);
        result.Value.UpdatedDate.Should().Be(DateTime.MinValue);
        eventService.Verify(x => x.HandleImportLearnersCost(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<DateTime>()), Times.Never);
        importJobStateRepository.Verify(x => x.GetOrCreateJobState(It.IsAny<long>(), It.IsAny<JobName>(), It.IsAny<CancellationToken>()), Times.Never);
        timelineGenerator.Verify(x => x.Create(It.IsAny<TimelineData>()), Times.Never);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Projection_Is_Returned_When_A_Reimport_Is_Pending_After_A_Previous_Successful_Import(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        importJobState.JobState = JobState.Pending;
        importJobState.LastSuccessfulImportDate = DateTime.UtcNow.AddDays(-1);

        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);

        importJobStateRepository
            .Setup(x => x.GetJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 12,
            HistoricLevyIn = [],
            TriggerRefresh = false
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result!.Value.Should().NotBeNull();
        result.Value!.Projections.Should().HaveCount(request.Months);
        result.Value.LastSuccessfulImportDate.Should().Be(importJobState.LastSuccessfulImportDate);
        result.Value.UpdatedDate.Should().Be(importJobState.UpdatedDate);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_Transfer_Costs_Are_Projected_Separately_From_Committed_Learner_Costs_And_Balance_Does_Not_Go_Below_Zero(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow);
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 1,
                    AccountId = accountId,
                    IsTransfer = false,
                    TotalCost = 375m,
                    TotalPaid = 0m,
                    Dob = now.AddYears(-30),
                    StartDate = now.AddMonths(-1),
                    EndDate = now.AddMonths(1),
                    Status = ApprenticeshipStatus.Live,
                },
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 2,
                    AccountId = accountId,
                    IsTransfer = true,
                    TotalCost = 750m,
                    TotalPaid = 0m,
                    Dob = now.AddYears(-30),
                    StartDate = now.AddMonths(-1),
                    EndDate = now.AddMonths(1),
                    Status = ApprenticeshipStatus.Live,
                }
            ]);
        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest()
        {
            Months = 3,
            HistoricLevyIn = []
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        var projections = result.Value!.Projections;
        projections.Should().HaveCount(request.Months);
        projections.Should().AllSatisfy(x => {
            x.LevyOutSummary.CommittedLearnerCost.Should().Be(100m);
            x.LevyOutSummary.CommittedTransferOut.Should().Be(200m);
        });
        projections[0].LevyOutSummary.CommittedLearnerFinalPaymentCost.Should().Be(0m);
        projections[0].LevyOutSummary.CommittedTransferOutFinalPaymentCost.Should().Be(0m);
        projections[^1].LevyOutSummary.CommittedLearnerFinalPaymentCost.Should().Be(75m);
        projections[^1].LevyOutSummary.CommittedTransferOutFinalPaymentCost.Should().Be(150m);
        projections[^1].ClosingBalance.Should().Be(0m);
        result.Value.DateEstimateEntersCoinvestment.Should().Be(now.ToPeriod().ToDateTime(TimeOnly.MinValue), "The Employer is in coinvestment from the first month");
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Estimated_Committed_Costs_Are_The_Remaining_Costs_Split_By_Transfer(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow);
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 1,
                    AccountId = accountId,
                    IsTransfer = false,
                    TotalCost = 375m,
                    TotalPaid = 100m,
                    StartDate = now.AddMonths(-2),
                    EndDate = now.AddMonths(1),
                    Status = ApprenticeshipStatus.Live,
                },
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 2,
                    AccountId = accountId,
                    IsTransfer = false,
                    TotalCost = 1500m,
                    TotalPaid = 0m,
                    StartDate = now,
                    EndDate = now.AddMonths(12),
                    Status = ApprenticeshipStatus.Live,
                },
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 3,
                    AccountId = accountId,
                    IsTransfer = true,
                    TotalCost = 750m,
                    TotalPaid = 200m,
                    StartDate = now.AddMonths(-2),
                    EndDate = now.AddMonths(1),
                    Status = ApprenticeshipStatus.Live,
                },
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 4,
                    AccountId = accountId,
                    IsTransfer = true,
                    TotalCost = 1000m,
                    TotalPaid = 1000m,
                    StartDate = now.AddMonths(-12),
                    EndDate = now.AddMonths(-1),
                    Status = ApprenticeshipStatus.Completed,
                }
            ]);
        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 3,
            HistoricLevyIn = []
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result.Value!.TotalEstimatedCommitedCost.Should().Be(275m + 1500m);
        result.Value.TotalEstimatedCommitedTransferCost.Should().Be(550m);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Estimated_Committed_Costs_Only_Include_Apprenticeships_With_Remaining_Cost(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow);

        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([
                // included
                Summary(1, false, ApprenticeshipStatus.Live, 375m, 100m),
                Summary(2, false, ApprenticeshipStatus.WaitingToStart, 1500m, 0m),
                Summary(3, false, ApprenticeshipStatus.Paused, 1000m, 0m),
                Summary(4, true, ApprenticeshipStatus.Live, 750m, 200m),
                Summary(5, true, ApprenticeshipStatus.WaitingToStart, 600m, 0m),
                Summary(6, true, ApprenticeshipStatus.Paused, 800m, 0m),
                // excluded
                Summary(7, false, ApprenticeshipStatus.Completed, 375m, 300m),
                Summary(8, false, ApprenticeshipStatus.Stopped, 2000m, 500m),
                Summary(9, false, ApprenticeshipStatus.Unknown, 3000m, 0m),
                Summary(10, true, ApprenticeshipStatus.Completed, 450m, 360m),
                Summary(11, true, ApprenticeshipStatus.Stopped, 900m, 100m),
            ]);
        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 3,
            HistoricLevyIn = []
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        result.Value!.TotalEstimatedCommitedCost.Should().Be(275m + 1500m + 1000m);
        result.Value.TotalEstimatedCommitedTransferCost.Should().Be(550m + 600m + 800m);
        return;

        ApprenticeshipPaymentSummaryEntity Summary(long id, bool isTransfer, ApprenticeshipStatus status, decimal totalCost, decimal totalPaid) => new()
        {
            ApprenticeshipId = id,
            AccountId = accountId,
            IsTransfer = isTransfer,
            TotalCost = totalCost,
            TotalPaid = totalPaid,
            StartDate = now.AddMonths(-1),
            EndDate = now.AddMonths(6),
            Status = status,
        };
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_All_Levy_Expires_After_Its_Expiry_Period_When_There_Are_No_Estimated_Values(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow);
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);

        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        // levy received before August 2026 expires after 24 months, and from then after 12 months
        var policyChange = new DateOnly(2026, 8, 1);
        var levyFundsIn = Enumerable.Range(-24, 24)
            .Select(i => now.ToPeriod().AddMonths(i))

            .Select(p => new CalendarPeriodAmount { Year = p.Year, Month = p.Month, Amount = p.Month * 100m })
            .ToList();
        var totalLevyIn = levyFundsIn.Sum(x => x.Amount);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 24,
            CurrentLevyFunds = totalLevyIn,
            HistoricLevyIn = [],
            LevyFundsInForExpiry = levyFundsIn
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        var projections = result.Value!.Projections;
        projections.Should().HaveCount(24);
        foreach (var projection in projections)
        {
            var period = new DateOnly(projection.Year, projection.Month, 1);
            var expectedExpiry = levyFundsIn
                .Where(x =>
                {
                    var received = new DateOnly(x.Year, x.Month, 1);
                    return received.AddMonths(received < policyChange ? 24 : 12) == period;
                })
                .Sum(x => x.Amount);
            projection.LevyOutSummary.ExpiredLevy.Should().Be(expectedExpiry);
        }
        projections.Sum(x => x.LevyOutSummary.ExpiredLevy).Should().Be(totalLevyIn);
        projections[^1].ClosingBalance.Should().Be(0m);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_No_Levy_Expires_When_The_Estimated_Spend_Matches_The_Levy_In_From_12_Months_Ago(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow);
        var levyFundsIn = Enumerable.Range(-12, 12)
            .Select(now.AddMonths)
            .Select(p => new CalendarPeriodAmount { Year = p.Year, Month = p.Month, Amount = p.Month * 100m })
            .ToList();
        var totalLevyIn = levyFundsIn.Sum(x => x.Amount);

        // one apprenticeship per projected month, each paid in full in that month (instalment plus completion),
        // costing the same as the levy that came in 12 months earlier
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([
                .. levyFundsIn.Select((levyIn, i) => new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = i + 1,
                    AccountId = accountId,
                    IsTransfer = false,
                    TotalCost = levyIn.Amount,
                    TotalPaid = 0m,
                    StartDate = now.AddMonths(i - 1),
                    EndDate = now.AddMonths(i - 1),
                    Status = i == 0 ? ApprenticeshipStatus.Live : ApprenticeshipStatus.WaitingToStart,
                })
            ]);

        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest
        {
            Months = 12,
            CurrentLevyFunds = totalLevyIn,
            HistoricLevyIn = [],
            LevyFundsInForExpiry = levyFundsIn
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        var projections = result.Value!.Projections;
        projections.Should().HaveCount(12);
        projections.TrueForAll(x => x.LevyOutSummary.ExpiredLevy == 0).Should().BeTrue();
        projections[^1].ClosingBalance.Should().Be(0m);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_This_Months_Payments_Are_Used_When_The_Projection_Starts_From_This_Month(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        //Arrange
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);
        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);
        eventService.Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate)).Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest
        {
            StartPeriod = null,
            Months = 2,
            CurrentLevyFunds = 5000m,
            CurrentPayments = new CollectionPeriodPayments
            {
                PeriodEndCompleted = true,
                Payments = [new CollectionPeriodPaymentTotal { FundingSource = FundingSource.Levy, TransactionType = TransactionType.Learning, Amount = 999m }]
            }
        };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        result.Should().NotBeNull();
        var timeLine = result.Value;
        timeLine!.Projections[0].LevyOutSummary.CommittedLearnerCost.Should().Be(999m);
        timeLine.Projections[0].ClosingBalance.Should().Be(5000m);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Import_Is_Not_Triggered_And_No_Job_Is_Created_When_A_Refresh_Is_Not_Requested(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);
        importJobStateRepository
            .Setup(x => x.GetJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);

        var request = new PostEmployerFundingProjectionRequest { HistoricLevyIn = [], TriggerRefresh = false };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        eventService.Verify(x => x.HandleImportLearnersCost(It.IsAny<Guid>(), It.IsAny<long>(), It.IsAny<DateTime>()), Times.Never);
        importJobStateRepository.Verify(x => x.GetOrCreateJobState(It.IsAny<long>(), It.IsAny<JobName>(), It.IsAny<CancellationToken>()), Times.Never);
        result!.Value!.LastSuccessfulImportDate.Should().Be(importJobState.LastSuccessfulImportDate);
        result!.Value!.UpdatedDate.Should().Be(importJobState.UpdatedDate);
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Import_Is_Triggered_After_The_Projection_Has_Been_Generated(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Frozen] Mock<ITimelineGenerator> timelineGenerator,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var calls = new List<string>();

        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, token))
            .ReturnsAsync([]);
        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, token))
            .ReturnsAsync(importJobState);
        timelineGenerator
            .Setup(x => x.Create(It.IsAny<TimelineData>()))
            .Callback(() => calls.Add(nameof(ITimelineGenerator.Create)))
            .Returns(new EstimatesTimeline { AccountId = accountId });
        eventService
            .Setup(x => x.HandleImportLearnersCost(importJobState.Id, accountId, importJobState.LastSuccessfulImportDate))
            .Callback(() => calls.Add(nameof(IEventService.HandleImportLearnersCost)))
            .Returns(Task.CompletedTask);

        var request = new PostEmployerFundingProjectionRequest { HistoricLevyIn = [], TriggerRefresh = true };

        // act
        await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            timelineGenerator.Object,
            accountId,
            request,
            token);

        // assert
        calls.Should().Equal(nameof(ITimelineGenerator.Create), nameof(IEventService.HandleImportLearnersCost));
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Date_The_Estimate_Enters_Coinvestment_Is_Returned_When_It_Is_After_The_Requested_Months(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow).ToPeriod();
        SetupCoinvestmentFromSixthMonth(accountId, now, now.AddYears(-30), importJobState, apprenticeshipSummariesRepository, importJobStateRepository);

        var request = new PostEmployerFundingProjectionRequest { Months = 3, CurrentLevyFunds = 550m, HistoricLevyIn = [], TriggerRefresh = true };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        var timeline = result!.Value!;
        timeline.Projections.Should().HaveCount(request.Months);
        timeline.Projections.Should().AllSatisfy(x => x.CoInvestmentCosts.Should().BeNull());
        timeline.Projections[^1].ClosingBalance.Should().Be(250m);
        timeline.DateEstimateEntersCoinvestment.Should().Be(now.AddMonths(5).ToDateTime(TimeOnly.MinValue));
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_The_Date_The_Estimate_Enters_Coinvestment_Is_The_First_Month_With_Coinvestment_When_It_Is_Within_The_Requested_Months(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow).ToPeriod();
        SetupCoinvestmentFromSixthMonth(accountId, now, now.AddYears(-30), importJobState, apprenticeshipSummariesRepository, importJobStateRepository);

        var request = new PostEmployerFundingProjectionRequest { Months = 8, CurrentLevyFunds = 550m, HistoricLevyIn = [], TriggerRefresh = true };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        var timeline = result!.Value!;
        timeline.Projections.Should().HaveCount(request.Months);
        timeline.Projections[..5].Should().AllSatisfy(x => x.CoInvestmentCosts.Should().BeNull());
        timeline.Projections[5].CoInvestmentCosts.Should().Be(12.5m);
        timeline.DateEstimateEntersCoinvestment.Should().Be(
            new DateTime(timeline.Projections[5].Year, timeline.Projections[5].Month, 1));
    }

    [Test, RecursiveMoqAutoData]
    public async Task Then_No_Date_Returned_When_Fully_Funded_By_Government(
        long accountId,
        ImportJobStateEntity importJobState,
        [Frozen] Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        [Frozen] Mock<IImportJobStateRepository> importJobStateRepository,
        [Frozen] Mock<IEventService> eventService,
        [Greedy] FundingProjectionController controller,
        CancellationToken token)
    {
        // arrange
        var now = DateOnly.FromDateTime(DateTime.UtcNow).ToPeriod();
        SetupCoinvestmentFromSixthMonth(accountId, now, now.AddYears(-20), importJobState, apprenticeshipSummariesRepository, importJobStateRepository);

        var request = new PostEmployerFundingProjectionRequest { Months = 8, CurrentLevyFunds = 550m, HistoricLevyIn = [], TriggerRefresh = true };

        // act
        var result = await controller.PostEmployerFundingProjection(
            apprenticeshipSummariesRepository.Object,
            importJobStateRepository.Object,
            eventService.Object,
            new TimelineGenerator(new ExpiredFunds(), new CoInvestmentEstimator(new ApprenticeshipOrderingStrategy())),
            accountId,
            request,
            token) as Ok<EstimatesTimeline>;

        // assert
        var timeline = result!.Value!;
        timeline.Projections[5].CoInvestmentCosts.Should().Be(0m);
        timeline.Projections[5].DfeCoInvestmentCost.Should().Be(50m);
        timeline.DateEstimateEntersCoinvestment.Should().BeNull();
    }

    private static void SetupCoinvestmentFromSixthMonth(
        long accountId,
        DateOnly now,
        DateOnly dob,
        ImportJobStateEntity importJobState,
        Mock<IApprenticeshipPaymentSummariesRepository> apprenticeshipSummariesRepository,
        Mock<IImportJobStateRepository> importJobStateRepository)
    {
        apprenticeshipSummariesRepository
            .Setup(x => x.GetApprenticeshipPaymentSummariesAsync(accountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ApprenticeshipPaymentSummaryEntity
                {
                    ApprenticeshipId = 1,
                    AccountId = accountId,
                    IsTransfer = false,
                    TotalCost = 2000m,
                    TotalPaid = 0m,
                    Dob = dob,
                    StartDate = now.AddMonths(-1),
                    EndDate = now.AddMonths(14),
                    Status = ApprenticeshipStatus.Live,
                }
            ]);

        importJobStateRepository
            .Setup(x => x.GetOrCreateJobState(accountId, JobName.ImportLearnersCost, It.IsAny<CancellationToken>()))
            .ReturnsAsync(importJobState);
    }
}
