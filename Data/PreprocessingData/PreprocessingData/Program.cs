using CommandLine;

namespace PreprocessingData;

class Program
{
    static int Main(string[] args)
    {
        return Parser.Default.ParseArguments<ParseOptions, LoadOptions>(args)
            .MapResult(
                (ParseOptions o) => { FileProcessor.ProcessFiles(o.InputFolder, o.OutputFolder); return 0; },
                (LoadOptions o) => { DatabaseLoader.Load(o.InputFolder, o.ConnectionString, o.ClearExisting); return 0; },
                _ => 1);
    }
}

[Verb("parse", HelpText = "Convert input files to staging files without connecting to a database.")]
public class ParseOptions
{
    [Option('i', "inputFolder", Required = true, HelpText = "Input directory with voter files")]
    public string InputFolder { get; set; } = "";

    [Option('o', "outputFolder", Required = true, HelpText = "Directory for generated files")]
    public string OutputFolder { get; set; } = "";
}

[Verb("load", HelpText = "Load generated staging files into the database.")]
public class LoadOptions
{
    [Option('i', "inputFolder", Required = true, HelpText = "Directory containing generated files")]
    public string InputFolder { get; set; } = "";

    [Option('c', "connectionString", Required = true, HelpText = "SQL Server connection string")]
    public string ConnectionString { get; set; } = "";

    [Option("clear-existing", HelpText = "Truncate the four staging tables before loading")]
    public bool ClearExisting { get; set; }
}
