-- R18 (Sinan decision 12, 20 Dec 2026): CK_ContractAllocationRevisions_Facts acceptance on REAL SQL Server.
-- Isolated and synthetic: tempdb only, no company data, no application schema. The CHECK below is the C# constant
-- SalesDbContext.ContractAllocationRevisionFactsConstraint VERBATIM (SalesContractAllocationFactsConstraintTests pins it).
-- Run: sqlcmd -b -S <isolated synthetic instance> -i R18_ContractAllocationRevisionFacts.sql  → exit 0 = every case as expected.
-- Every refused row is otherwise valid (identity, quantity, sequence, reason, correlation), so 547 can only come from the cover rule.
SET NOCOUNT ON;
SET XACT_ABORT OFF;
IF OBJECT_ID('tempdb..#R18') IS NOT NULL DROP TABLE #R18;
CREATE TABLE #R18 (
    [Revision] int NOT NULL, [Sequence] int NOT NULL, [Quantity] decimal(18,3) NOT NULL, [Delta] decimal(18,3) NOT NULL,
    [Change] int NOT NULL, [RecordedBy] nvarchar(128) NOT NULL, [Reason] nvarchar(4000) NULL,
    [CoveredByOrderRevision] int NULL, [CoveredByApprover] nvarchar(128) NULL, [CorrelationId] nvarchar(128) NOT NULL,
    CONSTRAINT [CK_R18_Facts] CHECK ([Revision] >= 1 AND [Sequence] >= 1 AND [Quantity] >= 0 AND [Delta] <> 0 AND [Change] IN (1, 2, 3, 4) AND (([Revision] = 1 AND [Change] = 1 AND [Quantity] > 0 AND [Delta] = [Quantity]) OR ([Revision] > 1 AND [Change] <> 1)) AND ([Change] <> 3 OR [Quantity] = 0) AND ([Reason] IS NULL OR LEN([Reason]) > 0) AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND (([Delta] > 0 AND [CoveredByOrderRevision] IS NOT NULL AND [CoveredByOrderRevision] >= 0 AND [CoveredByApprover] IS NOT NULL AND LEN([CoveredByApprover]) > 0 AND [CoveredByApprover] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2) OR ([Delta] < 0 AND [CoveredByOrderRevision] IS NULL AND [CoveredByApprover] IS NULL))));

DECLARE @Cases TABLE ([Name] nvarchar(200) NOT NULL, [Expected] bit NOT NULL, [Revision] int NOT NULL, [Sequence] int NOT NULL,
    [Quantity] decimal(18,3) NOT NULL, [Delta] decimal(18,3) NOT NULL, [Change] int NOT NULL, [RecordedBy] nvarchar(128) NOT NULL,
    [Reason] nvarchar(4000) NULL, [CoveredByOrderRevision] int NULL, [CoveredByApprover] nvarchar(128) NULL);
INSERT INTO @Cases VALUES
 -- accepted (Expected = 1)
 (N'bind, first approved revision 0, independent approver', 1, 1, 1, 20, 20, 1, N'synthetic-seller', NULL, 0, N'synthetic-order-approver'),
 (N'increase 20 -> 22 under the new 22 t approval (revision 1)', 1, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, 1, N'synthetic-order-approver'),
 (N're-bind by revision after a withdrawal', 1, 4, 4, 5, 5, 2, N'synthetic-seller', N'SENTETIK', 1, N'synthetic-order-approver'),
 (N'decrease 22 -> 21, no evidence', 1, 3, 3, 21, -1, 2, N'synthetic-seller', NULL, NULL, NULL),
 (N'withdrawal to 0, no evidence', 1, 3, 3, 0, -22, 3, N'synthetic-seller', N'SENTETIK', NULL, NULL),
 (N'release, no evidence', 1, 3, 3, 15, -7, 4, N'synthetic-planner', N'SENTETIK', NULL, NULL),
 -- refused (Expected = 0)
 (N'bind without either evidence', 0, 1, 1, 20, 20, 1, N'synthetic-seller', NULL, NULL, NULL),
 (N'increase without either evidence (old rule let this through)', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, NULL, NULL),
 (N'increase with the revision only', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, 1, NULL),
 (N'increase with the approver only', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, NULL, N'synthetic-order-approver'),
 (N'increase with a blank approver', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, 1, N''),
 (N'increase with a whitespace approver', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, 1, N'   '),
 (N'increase with a negative order revision', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, -1, N'synthetic-order-approver'),
 (N'increase approved by the actor', 0, 2, 2, 22, 2, 2, N'synthetic-seller', NULL, 1, N'synthetic-seller'),
 (N'decrease carrying the old evidence', 0, 3, 3, 21, -1, 2, N'synthetic-seller', NULL, 1, N'synthetic-order-approver'),
 (N'decrease carrying the revision only', 0, 3, 3, 21, -1, 2, N'synthetic-seller', NULL, 1, NULL),
 (N'release carrying the approver only', 0, 3, 3, 15, -7, 4, N'synthetic-planner', N'SENTETIK', NULL, N'synthetic-order-approver');

DECLARE @Failures int = 0, @Name nvarchar(200), @Expected bit, @Accepted bit;
DECLARE cases CURSOR LOCAL FAST_FORWARD FOR SELECT [Name], [Expected] FROM @Cases;
OPEN cases;
FETCH NEXT FROM cases INTO @Name, @Expected;
WHILE @@FETCH_STATUS = 0
BEGIN
    BEGIN TRY
        INSERT INTO #R18 ([Revision], [Sequence], [Quantity], [Delta], [Change], [RecordedBy], [Reason], [CoveredByOrderRevision],
            [CoveredByApprover], [CorrelationId])
        SELECT [Revision], [Sequence], [Quantity], [Delta], [Change], [RecordedBy], [Reason], [CoveredByOrderRevision],
            [CoveredByApprover], N'synthetic-correlation' FROM @Cases WHERE [Name] = @Name;
        SET @Accepted = 1;
        DELETE FROM #R18;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() <> 547 THROW;
        SET @Accepted = 0;
    END CATCH;
    IF @Accepted <> @Expected
    BEGIN
        SET @Failures += 1;
        PRINT CONCAT(N'UNEXPECTED: ', @Name, N' (expected ', @Expected, N', accepted ', @Accepted, N')');
    END
    ELSE PRINT CONCAT(N'ok: ', @Name);
    FETCH NEXT FROM cases INTO @Name, @Expected;
END;
CLOSE cases;
DEALLOCATE cases;
DROP TABLE #R18;
IF @Failures > 0 THROW 50918, N'R18 CK_ContractAllocationRevisions_Facts: unexpected outcomes.', 1;
PRINT N'R18: every case as expected.';
