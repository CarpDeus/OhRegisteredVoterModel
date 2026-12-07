using System.Data;
using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using PreprocessingData;

namespace PreprocessingData.Tests.Services;

public class DataProcessingTests
{
    [Test]
    public void CreateVoterTable_CompleteVoter_MapsEveryFieldWithoutIdentity()
    {
        // Arrange
        string[] fields = Enumerable.Range(0, 46).Select(i => i.ToString("D2", CultureInfo.InvariantCulture)).ToArray();
        fields[0] = "0000000000001";
        fields[3] = "Doe, \"Junior\"|Smith";
        fields[5] = "";
        fields[7] = "1980-01-02";
        fields[8] = "2024-01-02";
        fields[10] = "D";
        string[] expectedColumns =
        [
            "SOS_Voter_Id", "County_Number", "County_Id", "Last_Name", "First_Name", "Middle_Name",
            "Suffix", "Date_Of_Birth", "Registration_Date", "Voter_Status", "Party_Affiliation",
            "Residential_Address1", "Residential_Address_2_", "Residential_City", "Residential_State",
            "Residential_Zip", "Residential_Zip_Plus_4", "Residential_Country", "Residential_Postal_Code",
            "Mailing_Address1", "Mailing_Address_2_", "Mailing_City", "Mailing_State", "Mailing_Zip",
            "Mailing_Zip_Plus_4", "Mailing_Country", "Mailing_Postal_Code", "Career_Center", "City",
            "City_School_District", "County_Court__District", "Congressional_District", "Court_of_Appeals",
            "Education_Service_Center", "Exempted_Village_School_District", "Library_District",
            "Local_School_District", "Municipal_Court_District", "Precinct", "Precinct_Code_",
            "State_Board_of_Education", "State_Representative_District_", "State_Senate_District",
            "Township", "Village", "Ward"
        ];
        var expected = expectedColumns.Zip(fields).ToDictionary(pair => pair.First, pair => (object)pair.Second);
        var voter = new LineProcessor(fields, FileProcessor.VoterColumns, FileProcessor.VoterColumns, new ElectionData());

        // Act
        using var table = DataProcessing.CreateVoterTable([voter]);
        var actual = table.Columns.Cast<DataColumn>().ToDictionary(column => column.ColumnName, column => table.Rows[0][column]);

        // Assert
        actual.Should().BeEquivalentTo(expected);
    }

    [Test]
    public void CreateVoterTable_OverlengthField_RejectsInsteadOfTruncating()
    {
        // Arrange
        string[] fields = Enumerable.Repeat("", 46).ToArray();
        fields[0] = "voter-1";
        fields[3] = new string('x', 51);
        fields[7] = "1980-01-02";
        fields[8] = "2024-01-02";
        var voter = new LineProcessor(fields, FileProcessor.VoterColumns, FileProcessor.VoterColumns, new ElectionData());

        // Act
        Action act = () => { using var table = DataProcessing.CreateVoterTable([voter]); };

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void CreateHistoryTable_EmptyAndTwoCharacterFlags_PreservesAllRecords()
    {
        // Arrange
        const string voterId = "0000000000001";
        string electionName = new('E', 50);
        var voter = new LineProcessor
        {
            VoterId = voterId,
            VoterHistoricalData = new Dictionary<string, string>
            {
                [electionName] = "",
                ["Primary-2024-03-19"] = "XX"
            }
        };
        object[][] expected =
        [
            [voterId, electionName, ""],
            [voterId, "Primary-2024-03-19", "XX"]
        ];

        // Act
        using var table = DataProcessing.CreateHistoryTable([voter]);

        // Assert
        table.Rows.Cast<DataRow>().Select(row => row.ItemArray).Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Test]
    public void CreateHistoryTable_OverlengthFlag_RejectsInsteadOfTruncating()
    {
        // Arrange
        var voter = new LineProcessor
        {
            VoterId = "voter-1",
            VoterHistoricalData = new Dictionary<string, string> { ["Primary-2024-03-19"] = "XXX" }
        };

        // Act
        Action act = () => { using var table = DataProcessing.CreateHistoryTable([voter]); };

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void CreateCountTable_VotersWithAndWithoutHistory_WritesTypedDatesAndExactCounts()
    {
        // Arrange
        var voters = new List<LineProcessor>
        {
            new() { VoterId = "voter-1", RegistrationDate = new DateOnly(2024, 1, 2) },
            new()
            {
                VoterId = "voter-2",
                RegistrationDate = new DateOnly(2020, 2, 29),
                VoterHistoricalData = new Dictionary<string, string>
                {
                    ["Primary-2024-03-19"] = "D",
                    ["General-2024-11-05"] = ""
                }
            }
        };
        object[][] expected =
        [
            ["voter-1", new DateTime(2024, 1, 2), 0],
            ["voter-2", new DateTime(2020, 2, 29), 2]
        ];

        // Act
        using var table = DataProcessing.CreateCountTable(voters);

        // Assert
        table.Rows.Cast<DataRow>().Select(row => row.ItemArray).Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
    }

    [Test]
    public void CreateElectionTable_ValidElection_WritesNameTypedDateAndType()
    {
        // Arrange
        var elections = new ElectionData { new("Primary-2024-03-19") };
        object[] expected = ["Primary-2024-03-19", new DateTime(2024, 3, 19), "Primary"];

        // Act
        using var table = DataProcessing.CreateElectionTable(elections);

        // Assert
        table.Rows[0].ItemArray.Should().Equal(expected);
    }
}
