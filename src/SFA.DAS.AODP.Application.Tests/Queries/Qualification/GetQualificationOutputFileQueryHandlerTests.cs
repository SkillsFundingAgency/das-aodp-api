using AutoFixture;
using AutoFixture.AutoMoq;
using Moq;
using SFA.DAS.AODP.Application.Queries.Qualifications;
using SFA.DAS.AODP.Data.Entities.QaaQualification;
using SFA.DAS.AODP.Data.Entities.Qualification;
using SFA.DAS.AODP.Data.Providers;
using SFA.DAS.AODP.Data.Repositories.QaaQualification;
using SFA.DAS.AODP.Data.Repositories.Qualification;
using SFA.DAS.AODP.Infrastructure;
using System.Text;
using SFA.DAS.AODP.Testing.Testing;

namespace SFA.DAS.AODP.Application.UnitTests.Queries.Qualification
{
    public class GetQualificationOutputFileQueryHandlerTests : UnitTest
    {
        private readonly IFixture _fixture;
        private readonly Mock<IQualificationOutputFileRepository> _repo;
        private readonly Mock<IQaaQualificationRepository> _qaaRepo;
        private readonly Mock<IQualificationOutputFileLogRepository> _logRepo;
        private readonly Mock<IQaaFundingApprovalEndDateCalculator> _fundingApprovalEndDateCalculator;
        private readonly GetQualificationOutputFileQueryHandler _handler;

        private const string ErrorNoQualifications = "No qualifications found for the output file.";
        private const string ErrorGeneric = "Exception message";
        private const string ErrorUnexpected = "An unexpected error occurred while generating the output file.";
        private const string FileSuffix = "-AOdPOutputFile.csv";
        private const string CsvHeaderPrefixLong = "DateOfOfqualDataSnapshot,QualificationName,AwardingOrganisation,QualificationNumber,Level";
        private const string CsvHeaderPrefixShort = "DateOfOfqualDataSnapshot,QualificationName";

        #region Test data
        private GetQualificationOutputFileQuery _testRequest = new()
        {
            CurrentUsername = "Alaam Adams",
            PublicationDate = DateTime.UtcNow
        };
        #endregion

        public GetQualificationOutputFileQueryHandlerTests()
        {
            _fixture = new Fixture().Customize(new AutoMoqCustomization { ConfigureMembers = true });

            _repo = _fixture.Freeze<Mock<IQualificationOutputFileRepository>>();
            _qaaRepo = _fixture.Freeze<Mock<IQaaQualificationRepository>>();
            _logRepo = _fixture.Freeze<Mock<IQualificationOutputFileLogRepository>>();
            _logRepo.Setup(x => x.ListAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<QualificationOutputFileLog>());
            _fundingApprovalEndDateCalculator = _fixture.Freeze<Mock<IQaaFundingApprovalEndDateCalculator>>();

            _handler = _fixture.Create<GetQualificationOutputFileQueryHandler>();
        }

        [Fact]
        public async Task Then_Repository_Is_Called_Uploads_CSV_And_Returns_CSV_With_Two_Entries()
        {
            // Arrange
            var publicationDate = DateTime.UtcNow.Date;
            var active = new QualificationOutputFile
            {
                QualificationName = "Active Q",
                Age1619_FundingApprovalEndDate = publicationDate.AddDays(2)
            };
            var archived = new QualificationOutputFile
            {
                QualificationName = "Archived Q",
                Age1619_FundingApprovalEndDate = publicationDate.AddDays(-2)
            };

            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
            _repo.Setup(x => x.GetQualificationOutputFile())
                 .ReturnsAsync(new List<QualificationOutputFile> { active, archived });

            var datePrefix = publicationDate.ToString("yyyy-MM-dd");
            var expectedFile = $"{datePrefix}{FileSuffix}";


            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert – repository called
            _repo.Verify(x => x.GetQualificationOutputFile(), Times.Once);

            // Assert – high level response
            Assert.Multiple(() =>
            {
                Assert.True(result.Success);
                Assert.NotNull(result.Value);
                Assert.StartsWith(datePrefix, result.Value!.FileName);
                Assert.EndsWith(FileSuffix, result.Value.FileName);
                Assert.NotNull(result.Value.FileContent);
                Assert.NotEmpty(result.Value.FileContent);
            });

            // Assert – CSV content
            var csvText = Encoding.UTF8.GetString(result.Value.FileContent);
            var lines = csvText.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);


            Assert.Multiple(() =>
            {
                Assert.True(lines.Length >= 3, "CSV should contain header + two rows");
                Assert.StartsWith(CsvHeaderPrefixLong, lines[0]);

                // Row checks: names present and statuses correct
                var body = string.Join("\n", lines.Skip(1));
                Assert.Contains("Active Q", body);
                Assert.Contains(",Approved,", body);

                Assert.Contains("Archived Q", body);
                Assert.Contains(",Archived,", body);
            });

            _logRepo.Verify(x => x.CreateAsync(
                It.Is<QualificationOutputFileLog>(h =>
                    h.UserDisplayName == _testRequest.CurrentUsername &&
                    h.FileName == expectedFile &&
                    h.PublicationDate == _testRequest.PublicationDate &&
                    h.DownloadDate <= DateTime.UtcNow.AddSeconds(5) &&
                    h.DownloadDate >= DateTime.UtcNow.AddMinutes(-1)
                ),
                It.IsAny<CancellationToken>()), Times.Once);

        }

        [Fact]
        public async Task Then_No_Qualifications_Returns_Failure_And_No_Uploads()
        {
            // Arrange
            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
            _repo.Setup(x => x.GetQualificationOutputFile())
                 .ReturnsAsync(new List<QualificationOutputFile>());

            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert
            _repo.Verify(x => x.GetQualificationOutputFile(), Times.Once);

            Assert.Multiple(() =>
            {
                Assert.False(result.Success);
                Assert.Equal(ErrorNoQualifications, result.ErrorMessage);
                Assert.Null(result.InnerException);          
                Assert.NotNull(result.Value);                  
            });

            _logRepo.Verify(x => x.CreateAsync(It.IsAny<QualificationOutputFileLog>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Then_Exception_Is_Handled_And_Failure_Returned_No_Uploads()
        {
            // Arrange
            var ex = new Exception(ErrorGeneric);
            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
            _repo.Setup(x => x.GetQualificationOutputFile()).ThrowsAsync(ex);

            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert
            _repo.Verify(x => x.GetQualificationOutputFile(), Times.Once);

            Assert.Multiple(() =>
            {
                Assert.False(result.Success);
                Assert.Equal(ErrorUnexpected, result.ErrorMessage);
                Assert.NotNull(result.InnerException);      
                Assert.Equal(ex, result.InnerException);
                Assert.NotNull(result.Value);                   
            });

            _logRepo.Verify(x => x.CreateAsync(It.IsAny<QualificationOutputFileLog>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Then_Null_From_Repository_Is_Treated_As_Fault()
        {
            // Arrange
            _repo.Setup(x => x.GetQualificationOutputFile()).ReturnsAsync((List<QualificationOutputFile>?)null!);

            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert
            Assert.False(result.Success);
            Assert.Equal(ErrorCodes.UnexpectedError, result.ErrorCode);
            Assert.NotNull(result.InnerException); 

            _logRepo.Verify(x => x.CreateAsync(It.IsAny<QualificationOutputFileLog>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Then_Record_With_EndDate_Today_Set_To_PublicationStatus_Archive()
        {
            // Arrange: exactly today should be archived (since active is strictly > today)
            var todayUtc = DateTime.UtcNow.Date;
            var edge = new QualificationOutputFile
            {
                QualificationName = "Edge Q",
                Age1619_FundingApprovalEndDate = todayUtc
            };

            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
            _repo.Setup(x => x.GetQualificationOutputFile())
                 .ReturnsAsync(new List<QualificationOutputFile> { edge });

            var datePrefix = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var expectedFilename = $"{datePrefix}{FileSuffix}";

            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert
            Assert.True(result.Success, result.InnerException?.ToString());
            Assert.NotNull(result.Value);
            Assert.StartsWith(datePrefix, result.Value!.FileName);
            Assert.EndsWith("-AOdPOutputFile.csv", result.Value.FileName);
            Assert.NotEmpty(result.Value.FileContent);

            // Assert – CSV has header + one data row, and row is Archived (not Approved)
            var csv = Encoding.UTF8.GetString(result.Value.FileContent);
            var lines = csv.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

            // Header check: use whichever prefix your suite already uses
            Assert.True(lines.Length >= 2, "CSV should contain header + one row");
            Assert.StartsWith(CsvHeaderPrefixShort, lines[0]); // or CsvHeaderPrefixLong, whichever you use

            var data = lines.Skip(1).ToArray();
            Assert.Single(data);

            var row = data[0];
            Assert.Contains("Edge Q", row);
            Assert.Contains(",Archived,", row);   // status should be Archived
            Assert.DoesNotContain(",Approved,", row); // must not be Approved

        }

        [Fact]
        public async Task Then_Record_With_EndDate_After_PublicationDate_Is_Set_To_Approved()
        {
            // Arrange: future end date -> should be Approved
            _fixture.Inject<DateOnly?>(null);
            var academicYearEndDate = new DateOnly(2026, 07, 31);
            var snapshotDate = new DateTime(2026, 01, 01, 12, 00, 00);
            var startDate = new DateOnly(2023, 09, 01);
            var lastDateForRegistration = new DateOnly(2026, 08, 1);
            var qaaQualification = RegulatedQaaQualification.Create(snapshotDate, "aim", "title", "awarding body", startDate, lastDateForRegistration, SectorSubjectArea.AccountingAndFinance);
            var todayUtc = DateTime.UtcNow.Date;
            var future = new QualificationOutputFile
            {
                QualificationName = "Future Q",
                Age1619_FundingApprovalEndDate = todayUtc.AddDays(5)
            };

            var qaaQualificationInOutputFile = new QualificationOutputFile
            {
                QualificationName = "title",
            };

            _fundingApprovalEndDateCalculator.Setup(o => o.CalculateFundingApprovalEndDateAsync(qaaQualification, FundingStream.Age1619, It.IsAny<DateOnly>(), CancellationToken)).ReturnsAsync(academicYearEndDate);
            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([qaaQualification]);
            _repo.Setup(x => x.GetQualificationOutputFile())
                 .ReturnsAsync(new List<QualificationOutputFile> { future, qaaQualificationInOutputFile });

            var datePrefix = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var expectedFilename = $"{datePrefix}{FileSuffix}";

            // Act
            var result = await _handler.Handle(_testRequest, CancellationToken.None);

            // Assert – success and file basics
            Assert.True(result.Success, result.InnerException?.ToString());
            Assert.EndsWith(FileSuffix, result.Value!.FileName);

            // Assert – CSV content
            var csv = Encoding.UTF8.GetString(result.Value.FileContent);
            var lines = csv.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

            Assert.True(lines.Length >= 3, "CSV should contain header + two rows");
            var row = lines.Skip(1).First();

            Assert.Contains("Future Q", row);
            Assert.Contains(",Approved,", row);
            Assert.DoesNotContain(",Archived,", row);
        }

        [Fact]
        public async Task Then_PublicationDate_Different_From_RunDate_Is_Handled_Correctly()
        {
            // Arrange
            _fixture.Inject<DateOnly?>(null);
            var academicYearEndDate = new DateOnly(2026, 07, 31);
            var snapshotDate = new DateTime(2026, 01, 01, 12, 00, 00);
            var startDate = new DateOnly(2023, 09, 01);
            var lastDateForRegistration = new DateOnly(2026, 08, 1);
            var qaaQualification = RegulatedQaaQualification.Create(snapshotDate, "aim", "title", "awarding body", startDate, lastDateForRegistration, SectorSubjectArea.AccountingAndFinance);
            
            var publicationDate = DateTime.UtcNow.AddDays(-7).Date;
            var request = new GetQualificationOutputFileQuery
            {
                CurrentUsername = "Tester",
                PublicationDate = publicationDate
            };

            var qualification = new QualificationOutputFile
            {
                QualificationName = "Test Q",
                Age1619_FundingApprovalEndDate = publicationDate.AddDays(1)
            };

            _fundingApprovalEndDateCalculator.Setup(o => o.CalculateFundingApprovalEndDateAsync(qaaQualification, FundingStream.Age1619, It.IsAny<DateOnly>(), CancellationToken)).ReturnsAsync(academicYearEndDate);
            _qaaRepo.Setup(o => o.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([qaaQualification]);
            _repo.Setup(x => x.GetQualificationOutputFile())
                 .ReturnsAsync(new List<QualificationOutputFile> { qualification });

            // Act
            var result = await _handler.Handle(request, CancellationToken.None);

            // Assert
            Assert.True(result.Success, result.InnerException?.ToString());
            Assert.StartsWith(publicationDate.ToString("yyyy-MM-dd"), result.Value!.FileName);
            Assert.EndsWith("-AOdPOutputFile.csv", result.Value.FileName);

            _logRepo.Verify(x => x.CreateAsync(
                It.Is<QualificationOutputFileLog>(h =>
                    h.PublicationDate == publicationDate &&
                    h.DownloadDate.Date == DateTime.UtcNow.Date),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(-7, true)]
        [InlineData(0, false)]
        [InlineData(7, false)]
        [InlineData(null, true)]
        public async Task Then_QaaFundingRecalculation_DependsOnLastOutputFileDate(
            int? downloadDateOffset,
            bool expectedRecalculation)
        {
            // Arrange
            var lastChangedAt = new DateTime(2026, 03, 10);
            var snapshotDate = lastChangedAt.AddDays(14);
            var publicationDate = new DateTime(2026, 03, 25);
            var fundingEndDate = new DateOnly(2026, 07, 31);

            var qualification = RegulatedQaaQualification.Create(
                snapshotDate,
                "aim",
                "title",
                "awarding body",
                new DateOnly(2023, 09, 01),
                new DateOnly(2026, 08, 01),
                SectorSubjectArea.AccountingAndFinance);

            qualification.SetChangeOutcome(
                QaaImportComparisonOutcome.NotChanged,
                QaaLastDateForRegistrationChangeType.NotChanged);

            typeof(RegulatedQaaQualification)
                .GetProperty(nameof(RegulatedQaaQualification.LastChangedAt))!
                .SetValue(qualification, lastChangedAt);

            IReadOnlyList<QualificationOutputFileLog> history =
                downloadDateOffset.HasValue
                    ? new List<QualificationOutputFileLog>
                    {
                        new()
                        {
                            DownloadDate = lastChangedAt.AddDays(
                                downloadDateOffset.Value)
                        }
                    }
                    : Array.Empty<QualificationOutputFileLog>();

            _logRepo
                .Setup(x => x.ListAsync(1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(history);

            _qaaRepo
                .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync([qualification]);

            _fundingApprovalEndDateCalculator
                .Setup(x => x.CalculateFundingApprovalEndDateAsync(
                    qualification,
                    It.IsAny<FundingStream>(),
                    DateOnly.FromDateTime(publicationDate),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(fundingEndDate);

            _repo.Setup(x => x.GetQualificationOutputFile())
                .ReturnsAsync(new List<QualificationOutputFile>
                {
                    new() { QualificationName = "Test QAA qualification" }
                });

            var request = new GetQualificationOutputFileQuery
            {
                CurrentUsername = "Tester",
                PublicationDate = publicationDate
            };

            // Act
            var result = await _handler.Handle(request, CancellationToken.None);

            // Assert
            Assert.True(result.Success, result.InnerException?.ToString());

            _fundingApprovalEndDateCalculator.Verify(
                x => x.CalculateFundingApprovalEndDateAsync(
                    qualification,
                    It.IsAny<FundingStream>(),
                    DateOnly.FromDateTime(publicationDate),
                    It.IsAny<CancellationToken>()),
                expectedRecalculation ? Times.Exactly(3) : Times.Never());

            _qaaRepo.Verify(
                x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
                expectedRecalculation ? Times.Once() : Times.Never());

            _logRepo.Verify(
                x => x.ListAsync(1, It.IsAny<CancellationToken>()),
                Times.Once());

            Assert.Equal(
                expectedRecalculation ? 3 : 0,
                qualification.Fundings.Count);
        }
    }
}
