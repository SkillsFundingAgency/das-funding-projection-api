using FundingProjection.Api.Testing;
using FundingProjection.Api.Testing.DataCreation;
using SFA.DAS.FundingProjection.Api.Models.Responses;
using SFA.DAS.FundingProjection.Domain.Entities;

namespace FundingProjection.Api.IntegrationTests.Controllers.FundingProjectionControllerTests;

public class WhenProjectingWithoutACompletedImport : SqlBaseFixture
{
    [Test]
    public async Task Then_An_Empty_Projection_Is_Returned_Even_When_Data_Is_Provided()
    {
        // arrange
        var accountId = AccountIdGenerator.Next();
        await DbData.AddManyAsync([
            ApprenticeshipPaymentSummaryEntity.Create(accountId, x => x.Started(2).TotalPaid(200m))
        ]);

        // act
        var response = await Client.PostAsJsonAsync(ProjectionUrl.Create(accountId), ProjectionRequest.Create(6, 1000m, 500m));
        var timeline = await response.ReadContentAsAsync<EstimatesTimeline>();

        // assert
        response.Is.Ok();
        timeline.Should().NotBeNull();
        timeline.AccountId.Should().Be(accountId);
        timeline.Projections.Should().BeEmpty();
        timeline.TotalEstimatedCommitedCost.Should().Be(0);
        timeline.TotalEstimatedCommitedTransferCost.Should().Be(0);
        timeline.DateEstimateEntersCoinvestment.Should().BeNull();
        timeline.LastSuccessfulImportDate.Should().Be(DateTime.MinValue);
    }
}
