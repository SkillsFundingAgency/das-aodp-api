using Moq;
using SFA.DAS.AODP.Data.Entities.QaaQualification;
using SFA.DAS.AODP.Data.Entities.Qualification;
using SFA.DAS.AODP.Data.Providers;
using SFA.DAS.AODP.Testing.Testing;
using Shouldly;

namespace SFA.DAS.AODP.Data.UnitTests.Entities;

public class RegulatedQaaQualificationTests : UnitTest
{
    private const string TestAimCode = "Z1234567";
    private const string TestQualificationTitle = "Access to Higher Education Diploma (Science)";
    private const string TestAwardingBody = "Test Awarding Body";
    private readonly DateTime _testSnapshot = new(2024, 02, 15);
    private readonly DateOnly _testStartDate = new(2023, 09, 01);
    private readonly DateOnly _testLastRegistrationDate = new(2025, 08, 31);
    private readonly SectorSubjectArea _testSectorSubjectArea = SectorSubjectArea.FromTiers("1", "1");

    [Fact]
    public void Create_WithValidParameters_ReturnsInstanceWithCorrectValuesAndDefaults()
    {
        // Act
        var qualification = RegulatedQaaQualification.Create(
            _testSnapshot,
            TestAimCode,
            TestQualificationTitle,
            TestAwardingBody,
            _testStartDate,
            _testLastRegistrationDate,
            _testSectorSubjectArea);

        // Assert
        qualification.DateOfDataSnapshot.ShouldBe(_testSnapshot);
        qualification.AimCode.ShouldBe(TestAimCode);
        qualification.QualificationTitle.ShouldBe(TestQualificationTitle);
        qualification.AwardingBody.ShouldBe(TestAwardingBody);
        qualification.StartDate.ShouldBe(_testStartDate);
        qualification.LastDateForRegistration.ShouldBe(_testLastRegistrationDate);
        qualification.SectorSubjectArea.ShouldBe(_testSectorSubjectArea);
        qualification.Level.ShouldBe("Level 3");
        qualification.Type.ShouldBe("Access to Higher Education");
        qualification.Status.ShouldBe("Approved");
        qualification.Fundings.ShouldBeEmpty();
        qualification.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData(QaaImportComparisonOutcome.LastDateForRegistrationChanged, QaaLastDateForRegistrationChangeType.BroughtForward)]
    [InlineData(QaaImportComparisonOutcome.LastDateForRegistrationChanged, QaaLastDateForRegistrationChangeType.Extended)]
    [InlineData(QaaImportComparisonOutcome.New, QaaLastDateForRegistrationChangeType.BroughtForward)]
    [InlineData(QaaImportComparisonOutcome.New, QaaLastDateForRegistrationChangeType.Extended)]
    [InlineData(QaaImportComparisonOutcome.NotChanged, QaaLastDateForRegistrationChangeType.NotChanged)]
    public async Task SetFundingApprovalEndDate_EnsureFundingApprovalCalculatorRunsAndSetsApprovalEndDates(QaaImportComparisonOutcome outcome, QaaLastDateForRegistrationChangeType changeType)
    {
        // Arrange
        var mockQaaFundingApprovalEndDateCalculator = new Mock<IQaaFundingApprovalEndDateCalculator>();
        var snapshot1 = new DateTime(2024, 02, 15);
        var publicationDate = new DateTime(2026, 03, 10);
        var lastDateForRegistration = new DateOnly(2026, 03, 30);
        var qualification1 = RegulatedQaaQualification.Create(
            snapshot1, TestAimCode, TestQualificationTitle, TestAwardingBody,
            _testStartDate, lastDateForRegistration, _testSectorSubjectArea);
        SetId(qualification1, Guid.NewGuid());

        qualification1.SetChangeOutcome(outcome, changeType);

        // Expectations
        mockQaaFundingApprovalEndDateCalculator.Setup(o => o.CalculateFundingApprovalEndDateAsync(qualification1, FundingStream.Age1619, DateOnly.FromDateTime(publicationDate), CancellationToken)).ReturnsAsync(lastDateForRegistration);
        mockQaaFundingApprovalEndDateCalculator.Setup(o => o.CalculateFundingApprovalEndDateAsync(qualification1, FundingStream.AdvancedLearnerLoans, DateOnly.FromDateTime(publicationDate), CancellationToken)).ReturnsAsync(lastDateForRegistration);
        mockQaaFundingApprovalEndDateCalculator.Setup(o => o.CalculateFundingApprovalEndDateAsync(qualification1, FundingStream.LegalEntitlementL2L3, DateOnly.FromDateTime(publicationDate), CancellationToken)).ReturnsAsync(lastDateForRegistration);

        // Act
        await qualification1.SetFundingApprovalEndDateAsync(publicationDate, mockQaaFundingApprovalEndDateCalculator.Object, CancellationToken);

        // Assert
        qualification1.Fundings.Count.ShouldBe(3);
        qualification1.GetFundingApprovalEndDateForFundingStream(FundingStream.Age1619).ShouldBe(lastDateForRegistration);
        qualification1.GetFundingApprovalEndDateForFundingStream(FundingStream.AdvancedLearnerLoans).ShouldBe(lastDateForRegistration);
        qualification1.GetFundingApprovalEndDateForFundingStream(FundingStream.LegalEntitlementL2L3).ShouldBe(lastDateForRegistration);
    }

    [Theory]
    [InlineData(-7, true)]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(null, true)]
    public void RequiresFundingRecalculation_BasedOnLastOutputFileDate(
    int? downloadDateOffset,
    bool expectedResult)
    {
        // Arrange
        var lastChangedAt = new DateTime(2026, 03, 10);

        var qualification = RegulatedQaaQualification.Create(
            lastChangedAt,
            TestAimCode,
            TestQualificationTitle,
            TestAwardingBody,
            _testStartDate,
            _testLastRegistrationDate,
            _testSectorSubjectArea);

        qualification.SetChangeOutcome(
            QaaImportComparisonOutcome.NotChanged,
            QaaLastDateForRegistrationChangeType.NotChanged);

        typeof(RegulatedQaaQualification)
            .GetProperty(nameof(RegulatedQaaQualification.LastChangedAt))!
            .SetValue(qualification, lastChangedAt);

        DateTime? lastOutputFileDownloadDate = downloadDateOffset.HasValue
            ? lastChangedAt.AddDays(downloadDateOffset.Value)
            : null;

        // Act
        var result = qualification.RequiresFundingRecalculation(
            lastOutputFileDownloadDate);

        // Assert
        result.ShouldBe(expectedResult);
    }

    private static void SetId(RegulatedQaaQualification qualification, Guid id)
    {
        typeof(RegulatedQaaQualification)
            .GetProperty(nameof(RegulatedQaaQualification.Id))!
            .SetValue(qualification, id);
    }
}
