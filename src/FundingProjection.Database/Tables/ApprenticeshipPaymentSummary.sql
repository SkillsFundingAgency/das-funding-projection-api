CREATE TABLE dbo.[ApprenticeshipPaymentSummaries]
(
    [ApprenticeshipId]      BIGINT         NOT NULL,
    [AccountId]             BIGINT         NOT NULL,   -- the account whose levy funds the apprenticeship
    [IsTransfer]            BIT            NOT NULL DEFAULT 0,   -- 1 = AccountId funds another employer's apprentice via a levy transfer
    [Uln]                   BIGINT         NOT NULL,
    [Dob]                   DATE           NOT NULL,
    [Status]                NVARCHAR(30)   NOT NULL,
    [TotalCost]             DECIMAL(18,2)  NOT NULL,
    [TotalPaid]             DECIMAL(18,2)  NOT NULL DEFAULT 0,
    [StartDate]             DATE           NOT NULL,
    [EndDate]               DATE           NOT NULL,
    [ProviderId]            BIGINT         NOT NULL,
    [ProviderOrder]         SMALLINT       NULL,
    [ApprovalDate]          DATETIME       NOT NULL, -- when the provider & employer both approved the apprenticeship
    [FirstApprovalDate]     DATE           NULL, -- when the provider & employer both approved their first ever apprenticeship together
    [LearningType]          TINYINT        NOT NULL,
    [LastPaymentDate]       DATE           NULL,
    [LastPaymentAmount]     DECIMAL(18,2)  NULL,
    [LastUpdatedDate]       DATETIME2      NOT NULL DEFAULT GETDATE(),

    CONSTRAINT [PK_ApprenticeshipPaymentSummaries] PRIMARY KEY NONCLUSTERED ([ApprenticeshipId]),
)
GO

-- Every read is for one account, so the rows are clustered by account to be read in a single range with no key lookups
CREATE CLUSTERED INDEX [IX_ApprenticeshipPaymentSummaries_AccountId_EndDate] ON [dbo].[ApprenticeshipPaymentSummaries] ([AccountId], [EndDate])
GO