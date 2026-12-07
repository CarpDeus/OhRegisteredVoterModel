using FluentAssertions;
using NUnit.Framework;
using PreprocessingData;

namespace PreprocessingData.Tests.Services;

public class LineProcessorTests
{
    [Test]
    public void Constructor_QuotedCommaInLastName_PreservesParsedField()
    {
        // Arrange
        const int voterColumnCount = 46;
        const string expectedLastName = "Doe, Jr.";
        string[] voterColumns = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Voter{index}")
            .ToArray();
        string[] inputFields = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Field{index}")
            .ToArray();
        inputFields[3] = "\"Doe, Jr.\"";
        inputFields[7] = "1980-01-02";
        inputFields[8] = "2024-01-02";
        string voterInputData = string.Join(",", inputFields);

        // Act
        var processor = new LineProcessor(voterInputData, voterColumns, voterColumns, new ElectionData());

        // Assert
        processor.DataDetails.Last_Name.Should().Be(expectedLastName);
    }

    [Test]
    public void Constructor_InvalidBirthDate_RecordsValidationError()
    {
        // Arrange
        const int voterColumnCount = 46;
        const string invalidBirthDate = "not-a-date";
        const string expectedError = "Birthdate incorrectly formatted";
        string[] voterColumns = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Voter{index}")
            .ToArray();
        string[] inputFields = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Field{index}")
            .ToArray();
        inputFields[7] = invalidBirthDate;
        inputFields[8] = "2024-01-02";
        string voterInputData = string.Join(",", inputFields);

        // Act
        var processor = new LineProcessor(voterInputData, voterColumns, voterColumns, new ElectionData());

        // Assert
        processor.ErrorLog.Should().ContainSingle()
            .Which.Should().Be(new KeyValuePair<string, string>(expectedError, invalidBirthDate));
    }

    [Test]
    public void Constructor_ValidRegistrationDate_ParsesDate()
    {
        // Arrange
        const int voterColumnCount = 46;
        var expectedRegistrationDate = new DateOnly(2024, 1, 2);
        string[] voterColumns = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Voter{index}")
            .ToArray();
        string[] inputFields = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Field{index}")
            .ToArray();
        inputFields[7] = "1980-01-02";
        inputFields[8] = "2024-01-02";
        string voterInputData = string.Join(",", inputFields);

        // Act
        var processor = new LineProcessor(voterInputData, voterColumns, voterColumns, new ElectionData());

        // Assert
        processor.RegistrationDate.Should().Be(expectedRegistrationDate);
    }

    [Test]
    public void Constructor_RegistrationBeforeElection_IncludesElectionHistory()
    {
        // Arrange
        const int voterColumnCount = 46;
        const string futureElectionName = "Primary-2024-11-03";
        const string priorElectionName = "General-2020-11-03";
        const string futureElectionValue = "Registered";
        string[] voterColumns = Enumerable.Range(0, voterColumnCount)
            .Select(index => $"Voter{index}")
            .ToArray();
        string[] headerColumns = [.. voterColumns, futureElectionName, priorElectionName];
        string[] inputFields = Enumerable.Range(0, voterColumnCount + 2)
            .Select(index => $"Field{index}")
            .ToArray();
        inputFields[7] = "1980-01-02";
        inputFields[8] = "2024-01-02";
        inputFields[voterColumnCount] = futureElectionValue;
        inputFields[voterColumnCount + 1] = "PriorValue";
        var electionData = new ElectionData
        {
            new(futureElectionName),
            new(priorElectionName)
        };
        var expectedHistory = new KeyValuePair<string, string>(futureElectionName, futureElectionValue);
        string voterInputData = string.Join(",", inputFields);

        // Act
        var processor = new LineProcessor(voterInputData, voterColumns, headerColumns, electionData);

        // Assert
        processor.VoterHistoricalData.Should().ContainSingle()
            .Which.Should().Be(expectedHistory);
    }
}
