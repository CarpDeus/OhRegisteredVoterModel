using Microsoft.VisualBasic.FileIO;
using System.Text;

namespace PreprocessingData;

public static class FileProcessor
{
    internal static readonly string[] VoterColumns = {
        "SOS_VOTERID", "COUNTY_NUMBER", "COUNTY_ID", "LAST_NAME", "FIRST_NAME", "MIDDLE_NAME",
        "SUFFIX", "DATE_OF_BIRTH", "REGISTRATION_DATE", "VOTER_STATUS", "PARTY_AFFILIATION",
        "RESIDENTIAL_ADDRESS1", "RESIDENTIAL_SECONDARY_ADDR", "RESIDENTIAL_CITY", "RESIDENTIAL_STATE",
        "RESIDENTIAL_ZIP", "RESIDENTIAL_ZIP_PLUS4", "RESIDENTIAL_COUNTRY", "RESIDENTIAL_POSTALCODE",
        "MAILING_ADDRESS1", "MAILING_SECONDARY_ADDRESS", "MAILING_CITY", "MAILING_STATE",
        "MAILING_ZIP", "MAILING_ZIP_PLUS4", "MAILING_COUNTRY", "MAILING_POSTAL_CODE",
        "CAREER_CENTER", "CITY", "CITY_SCHOOL_DISTRICT", "COUNTY_COURT_DISTRICT",
        "CONGRESSIONAL_DISTRICT", "COURT_OF_APPEALS", "EDU_SERVICE_CENTER_DISTRICT",
        "EXEMPTED_VILL_SCHOOL_DISTRICT", "LIBRARY", "LOCAL_SCHOOL_DISTRICT", "MUNICIPAL_COURT_DISTRICT",
        "PRECINCT_NAME", "PRECINCT_CODE", "STATE_BOARD_OF_EDUCATION", "STATE_REPRESENTATIVE_DISTRICT",
        "STATE_SENATE_DISTRICT", "TOWNSHIP", "VILLAGE", "WARD"
    };

    public static string ArrayToPipeDelimitedString(string[] arrayToConvert)
    {
        var result = new StringBuilder();
        foreach (string field in arrayToConvert)
        {
            if (result.Length > 0) result.Append('|');
            if (!field.StartsWith('"')) result.Append('"');
            result.Append(field);
            if (!field.EndsWith('"')) result.Append('"');
        }
        return result.ToString();
    }

    internal static void WriteFields(TextWriter writer, params string[] fields)
    {
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0) writer.Write('|');
            writer.Write('"');
            writer.Write(fields[i].Replace("\"", "\"\""));
            writer.Write('"');
        }
        writer.WriteLine();
    }

    internal static TextFieldParser OpenParser(string path, string delimiter)
    {
        var parser = new TextFieldParser(path, Encoding.UTF8, true)
        {
            HasFieldsEnclosedInQuotes = true
        };
        parser.SetDelimiters(delimiter);
        return parser;
    }

    public static void ProcessFiles(string inputDirectory, string outputDirectory)
    {
        string input = Path.GetFullPath(inputDirectory);
        string output = Path.GetFullPath(outputDirectory);
        if (IsInside(input, output) || IsInside(output, input))
            throw new ArgumentException("Input and output directories must not overlap.");

        string[] inputFiles = Directory.GetFiles(input, "*", System.IO.SearchOption.AllDirectories);
        if (inputFiles.Length == 0) throw new InvalidDataException($"No input files found in {input}.");
        var targetNames = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string inputFile in inputFiles)
        {
            string relativeDirectory = Path.GetDirectoryName(Path.GetRelativePath(input, inputFile)) ?? "";
            string targetPrefix = Path.Combine(output, relativeDirectory, Path.GetFileNameWithoutExtension(inputFile));
            if (!targetNames.Add(targetPrefix))
                throw new InvalidDataException($"Input files would overwrite the same output: {targetPrefix}");
        }
        foreach (string inputFile in inputFiles)
        {
            string relativeDirectory = Path.GetDirectoryName(Path.GetRelativePath(input, inputFile)) ?? "";
            string targetDirectory = Path.Combine(output, relativeDirectory);
            Directory.CreateDirectory(targetDirectory);
            ProcessFile(inputFile, targetDirectory);
        }
    }

    private static bool IsInside(string parent, string path)
    {
        string relative = Path.GetRelativePath(parent, path);
        return relative == "." || (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative));
    }

    private static void ProcessFile(string inputFile, string outputDirectory)
    {
        string name = Path.GetFileNameWithoutExtension(inputFile);
        using var parser = OpenParser(inputFile, ",");
        string[] headers = parser.ReadFields() ?? throw new InvalidDataException($"Input file has no header: {inputFile}");
        if (headers.Length < VoterColumns.Length || !headers.Take(VoterColumns.Length).SequenceEqual(VoterColumns))
            throw new InvalidDataException($"Unexpected voter columns in {inputFile}.");
        var elections = headers.Skip(VoterColumns.Length).Select(header => new ElectionDataPoint(header)).ToArray();
        if (elections.Select(e => e.ElectionName).Distinct(StringComparer.Ordinal).Count() != elections.Length)
            throw new InvalidDataException($"Duplicate election headers in {inputFile}.");

        string[] outputFiles =
        {
            Path.Combine(outputDirectory, name + ".Voter.txt"),
            Path.Combine(outputDirectory, name + ".ElectionData.txt"),
            Path.Combine(outputDirectory, name + ".VoterCheck.txt"),
            Path.Combine(outputDirectory, name + ".Elections.txt")
        };
        try
        {
            using var voters = new StreamWriter(outputFiles[0], false, new UTF8Encoding(false), 65536);
            using var history = new StreamWriter(outputFiles[1], false, new UTF8Encoding(false), 65536);
            using var checks = new StreamWriter(outputFiles[2], false, new UTF8Encoding(false), 65536);
            using var electionWriter = new StreamWriter(outputFiles[3], false, new UTF8Encoding(false), 65536);
            WriteFields(voters, VoterColumns);
            WriteFields(history, "SOS_VOTERID", "ElectionName", "VoterRegisteredAs");
            WriteFields(checks, "SOS_VOTERID", "REGISTRATION_DATE", "NumberOfElectionRecords");
            WriteFields(electionWriter, "ElectionName", "ElectionDate", "ElectionType");
            foreach (var election in elections)
                WriteFields(electionWriter, election.ElectionName, election.ElectionDate.ToString("yyyy-MM-dd"), election.ElectionType);

            long voterCount = 0;
            long historyCount = 0;
            while (!parser.EndOfData)
            {
                string[] fields = parser.ReadFields() ?? throw new InvalidDataException($"Missing row in {inputFile}.");
                if (fields.Length != headers.Length)
                    throw new InvalidDataException($"Unexpected column count in {inputFile} near line {parser.LineNumber}.");
                DateOnly.TryParse(fields[8].Replace("\"", ""), out DateOnly registrationDate);
                WriteFields(voters, fields.Take(VoterColumns.Length).ToArray());
                int count = 0;
                for (int i = 0; i < elections.Length; i++)
                {
                    string value = fields[VoterColumns.Length + i];
                    if (registrationDate < elections[i].ElectionDate || value.Length < 2)
                    {
                        WriteFields(history, fields[0], elections[i].ElectionName, value);
                        count++;
                    }
                }
                WriteFields(checks, fields[0], registrationDate.ToString("yyyy-MM-dd"), count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                voterCount++;
                historyCount += count;
            }
            Console.WriteLine($"{name}: {voterCount:N0} voters, {historyCount:N0} election records");
        }
        catch
        {
            foreach (string outputFile in outputFiles)
                File.Delete(outputFile);
            throw;
        }
    }
}
