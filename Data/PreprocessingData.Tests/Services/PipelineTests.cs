using FluentAssertions;
using NUnit.Framework;
using PreprocessingData;

namespace PreprocessingData.Tests.Services;

public class PipelineTests
{
    [Test]
    public void ParseAndReadFiles_QuotedFieldsAndMultipleBatches_RoundTripsVotersAndHistory()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string input = Path.Combine(root, "input", "nested");
        string output = Path.Combine(root, "output");
        Directory.CreateDirectory(input);
        try
        {
            string[] fields = Enumerable.Repeat("", FileProcessor.VoterColumns.Length + 3).ToArray();
            fields[3] = "Doe, \"Junior\"|Smith";
            fields[4] = "First\nSecond";
            fields[7] = "1980-01-02";
            fields[8] = "2024-01-02";
            fields[46] = "D";
            fields[47] = "XX";
            fields[48] = "";
            string[] headers = [.. FileProcessor.VoterColumns, "Primary-2024-11-03", "General-2020-11-03", "Primary-2020-03-01"];
            using (var writer = new StreamWriter(Path.Combine(input, "voters.csv")))
            {
                writer.WriteLine(string.Join(",", headers.Select(CsvField)));
                for (int i = 0; i < 5001; i++)
                {
                    fields[0] = $"voter-{i}";
                    writer.WriteLine(string.Join(",", fields.Select(CsvField)));
                }
            }
            var received = new List<LineProcessor>();
            var batchSizes = new List<int>();
            ElectionData? receivedElections = null;
            fields[0] = "voter-0";
            var original = new LineProcessor(string.Join(",", fields.Select(CsvField)), FileProcessor.VoterColumns, headers,
                new ElectionData { new(headers[46]), new(headers[47]), new(headers[48]) });

            // Act
            FileProcessor.ProcessFiles(Path.Combine(root, "input"), output);
            DatabaseLoader.ReadFiles(DatabaseLoader.FindFiles(output), elections => receivedElections = elections, batch =>
            {
                batchSizes.Add(batch.Count);
                received.AddRange(batch);
            });

            // Assert
            batchSizes.Should().Equal(5000, 1);
            received.Should().HaveCount(5001);
            receivedElections.Should().HaveCount(3);
            received[0].DataDetails.Last_Name.Should().Be("Doe, \"Junior\"|Smith");
            System.Text.Json.JsonSerializer.Serialize(received[0]).Should().Be(System.Text.Json.JsonSerializer.Serialize(original));
            received[0].VoterHistoricalData.Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["Primary-2024-11-03"] = "D",
                ["Primary-2020-03-01"] = ""
            });
            received[5000].VoterId.Should().Be("voter-5000");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ReadFiles_HistoryLimitReached_FlushesBeforeVoterLimitWithoutSplittingHistory()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string input = Path.Combine(root, "input");
        string output = Path.Combine(root, "output");
        Directory.CreateDirectory(input);
        try
        {
            string[] elections = Enumerable.Range(1, 50).Select(day =>
                "Primary-" + new DateOnly(2025, 1, 1).AddDays(day).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            string[] fields = Enumerable.Repeat("", FileProcessor.VoterColumns.Length + elections.Length).ToArray();
            fields[7] = "1980-01-02";
            fields[8] = "2024-01-02";
            using (var writer = new StreamWriter(Path.Combine(input, "voters.csv")))
            {
                writer.WriteLine(string.Join(",", FileProcessor.VoterColumns.Concat(elections)));
                for (int i = 0; i < 1001; i++)
                {
                    fields[0] = $"voter-{i}";
                    writer.WriteLine(string.Join(",", fields));
                }
            }
            FileProcessor.ProcessFiles(input, output);
            var received = new List<(int Voters, int History)>();
            (int Voters, int History)[] expected = [(1000, 50000), (1, 50)];

            // Act
            DatabaseLoader.ReadFiles(DatabaseLoader.FindFiles(output), _ => { }, batch =>
                received.Add((batch.Count, batch.Sum(voter => voter.VoterHistoricalData.Count))));

            // Assert
            received.Should().Equal(expected);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ReadFiles_MissingHistoryRecord_ThrowsInsteadOfLoadingIncompleteVoter()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string input = Path.Combine(root, "input");
        string output = Path.Combine(root, "output");
        Directory.CreateDirectory(input);
        try
        {
            string[] fields = Enumerable.Repeat("", FileProcessor.VoterColumns.Length + 1).ToArray();
            fields[0] = "voter-1";
            fields[7] = "1980-01-02";
            fields[8] = "2024-01-02";
            fields[46] = "D";
            File.WriteAllLines(Path.Combine(input, "voters.csv"), [
                string.Join(",", FileProcessor.VoterColumns.Append("Primary-2024-11-03")),
                string.Join(",", fields)
            ]);
            FileProcessor.ProcessFiles(input, output);
            string history = Path.Combine(output, "voters.ElectionData.txt");
            File.WriteAllLines(history, File.ReadLines(history).Take(1).ToArray());
            int loaded = 0;

            // Act
            Action act = () => DatabaseLoader.ReadFiles(DatabaseLoader.FindFiles(output), _ => { }, batch => loaded += batch.Count);

            // Assert
            act.Should().Throw<InvalidDataException>();
            loaded.Should().Be(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ProcessFiles_InvalidLaterRow_RemovesAllPartialOutputFiles()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string input = Path.Combine(root, "input");
        string output = Path.Combine(root, "output");
        Directory.CreateDirectory(input);
        try
        {
            string[] validFields = Enumerable.Repeat("", FileProcessor.VoterColumns.Length + 1).ToArray();
            validFields[0] = "voter-1";
            validFields[7] = "1980-01-02";
            validFields[8] = "2024-01-02";
            validFields[46] = "D";
            string[] invalidFields = validFields[..^1];
            File.WriteAllLines(Path.Combine(input, "voters.csv"), [
                string.Join(",", FileProcessor.VoterColumns.Append("Primary-2024-11-03")),
                string.Join(",", validFields),
                string.Join(",", invalidFields)
            ]);
            string[] expectedOutputs =
            [
                Path.Combine(output, "voters.Voter.txt"),
                Path.Combine(output, "voters.ElectionData.txt"),
                Path.Combine(output, "voters.VoterCheck.txt"),
                Path.Combine(output, "voters.Elections.txt")
            ];

            // Act
            Action act = () => FileProcessor.ProcessFiles(input, output);

            // Assert
            act.Should().Throw<InvalidDataException>();
            expectedOutputs.Should().OnlyContain(path => !File.Exists(path));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ProcessFiles_OutputInsideInput_RejectsRecursiveOutput()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(root);
        try
        {
            // Act
            Action act = () => FileProcessor.ProcessFiles(root, Path.Combine(root, "output"));

            // Assert
            act.Should().Throw<ArgumentException>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void ProcessFiles_InputsWithSameStem_RejectsOutputCollision()
    {
        // Arrange
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string input = Path.Combine(root, "input");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "voters.csv"), "");
        File.WriteAllText(Path.Combine(input, "voters.txt"), "");
        try
        {
            // Act
            Action act = () => FileProcessor.ProcessFiles(input, Path.Combine(root, "output"));

            // Assert
            act.Should().Throw<InvalidDataException>();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static string CsvField(string field) => $"\"{field.Replace("\"", "\"\"")}\"";
}
