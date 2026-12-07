using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.VisualBasic.FileIO;

namespace PreprocessingData;

public static class DatabaseLoader
{
    public static void Load(string inputDirectory, string connectionString, bool clearExisting)
    {
        string[] voterFiles = FindFiles(inputDirectory);
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        if (clearExisting) DataProcessing.ClearData(connection);
        ReadFiles(voterFiles,
            elections => DataProcessing.AddElectionsToDb(elections, connection),
            voters => DataProcessing.AddVoterDataToDb(voters, connection));
    }

    internal static string[] FindFiles(string inputDirectory)
    {
        string[] voterFiles = Directory.GetFiles(inputDirectory, "*.Voter.txt", System.IO.SearchOption.AllDirectories);
        foreach (string suffix in new[] { ".ElectionData.txt", ".VoterCheck.txt", ".Elections.txt" })
        {
            foreach (string companionFile in Directory.EnumerateFiles(inputDirectory, "*" + suffix, System.IO.SearchOption.AllDirectories))
            {
                string voterFile = companionFile[..^suffix.Length] + ".Voter.txt";
                if (!File.Exists(voterFile))
                    throw new FileNotFoundException($"Missing voter file for {companionFile}.", voterFile);
            }
        }
        Array.Sort(voterFiles, StringComparer.Ordinal);
        if (voterFiles.Length == 0)
            throw new InvalidDataException($"No voter files found in {inputDirectory}.");

        foreach (string voterFile in voterFiles)
        {
            string prefix = voterFile[..^".Voter.txt".Length];
            foreach (string suffix in new[] { ".ElectionData.txt", ".VoterCheck.txt", ".Elections.txt" })
                if (!File.Exists(prefix + suffix))
                    throw new FileNotFoundException($"Missing companion file for {voterFile}.", prefix + suffix);
        }
        return voterFiles;
    }

    internal static void ReadFiles(string[] voterFiles, Action<ElectionData> writeElections, Action<List<LineProcessor>> writeVoters)
    {
        Int32 totalVoters = 0;
        Int32 voterRecords = 0;
        DateTime startedProcessing = DateTime.UtcNow;
        foreach (string voterFile in voterFiles)
        {
            string prefix = voterFile[..^".Voter.txt".Length];
            using var voters = FileProcessor.OpenParser(voterFile, "|");
            using var history = FileProcessor.OpenParser(prefix + ".ElectionData.txt", "|");
            using var checks = FileProcessor.OpenParser(prefix + ".VoterCheck.txt", "|");
            using var electionReader = FileProcessor.OpenParser(prefix + ".Elections.txt", "|");
            RequireHeader(voters, FileProcessor.VoterColumns, voterFile);
            RequireHeader(history, new[] { "SOS_VOTERID", "ElectionName", "VoterRegisteredAs" }, prefix + ".ElectionData.txt");
            RequireHeader(checks, new[] { "SOS_VOTERID", "REGISTRATION_DATE", "NumberOfElectionRecords" }, prefix + ".VoterCheck.txt");
            RequireHeader(electionReader, new[] { "ElectionName", "ElectionDate", "ElectionType" }, prefix + ".Elections.txt");

            var elections = new ElectionData();
            var electionNames = new HashSet<string>(StringComparer.Ordinal);
            while (!electionReader.EndOfData)
            {
                string[] fields = ReadRow(electionReader, 3, prefix + ".Elections.txt");
                var election = new ElectionDataPoint(fields[0]);
                if (!DateOnly.TryParseExact(fields[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
                    || date != election.ElectionDate || fields[2] != election.ElectionType || !electionNames.Add(election.ElectionName))
                    throw new InvalidDataException($"Invalid election row in {prefix}.Elections.txt.");
                elections.Add(election);
            }
            writeElections(elections);

            var batch = new List<LineProcessor>(DataProcessing.VoterBatchSize);
            int historyCount = 0;
            while (!voters.EndOfData)
            {
                string[] fields = ReadRow(voters, FileProcessor.VoterColumns.Length, voterFile);
                string[] check = ReadRow(checks, 3, prefix + ".VoterCheck.txt");
                var voter = new LineProcessor(fields, FileProcessor.VoterColumns, FileProcessor.VoterColumns, new ElectionData());
                if (check[0] != voter.VoterId
                    || !DateOnly.TryParseExact(check[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly registrationDate)
                    || registrationDate != voter.RegistrationDate
                    || !int.TryParse(check[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 0)
                    throw new InvalidDataException($"Invalid voter check row in {prefix}.VoterCheck.txt.");

                for (int i = 0; i < count; i++)
                {
                    string[] record = ReadRow(history, 3, prefix + ".ElectionData.txt");
                    if (record[0] != voter.VoterId || !electionNames.Contains(record[1]) || !voter.VoterHistoricalData.TryAdd(record[1], record[2]))
                        throw new InvalidDataException($"Invalid election history row in {prefix}.ElectionData.txt.");
                }
                batch.Add(voter);
                historyCount += count;
                if (batch.Count >= DataProcessing.VoterBatchSize || historyCount >= DataProcessing.HistoryBatchSize)
                {
                    totalVoters += batch.Count;
                    voterRecords += historyCount;
                    TimeSpan diff = DateTime.UtcNow - startedProcessing;
                    Console.WriteLine($"{diff.ToString(@"hh\:mm\:ss\.fff")}: Wrote {totalVoters:N0} voters with {voterRecords:N0} voting records");
                    writeVoters(batch);
                    batch.Clear();
                    historyCount = 0;
                }
            }
            if (!checks.EndOfData || !history.EndOfData)
                throw new InvalidDataException($"Extra rows in companion files for {voterFile}.");
            if (batch.Count > 0) writeVoters(batch);
        }
    }

    private static void RequireHeader(TextFieldParser parser, string[] expected, string path)
    {
        if (!(parser.ReadFields() ?? Array.Empty<string>()).SequenceEqual(expected))
            throw new InvalidDataException($"Unexpected header in {path}.");
    }

    private static string[] ReadRow(TextFieldParser parser, int count, string path)
    {
        string[] fields = parser.ReadFields() ?? throw new InvalidDataException($"Missing row in {path}.");
        if (fields.Length != count)
            throw new InvalidDataException($"Unexpected column count in {path} near line {parser.LineNumber}.");
        return fields;
    }
}
