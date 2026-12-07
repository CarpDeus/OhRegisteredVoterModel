using System.Data;
using Microsoft.Data.SqlClient;

namespace PreprocessingData;

public class DataProcessing
{
    internal const int VoterBatchSize = 5000;
    internal const int HistoryBatchSize = 250000;

    private static readonly (string Name, int Length, Func<VoterDataDetails, string> Value)[] VoterColumns =
    [
        ("County_Number", 2, v => v.County_Number),
        ("County_Id", 50, v => v.County_Id),
        ("Last_Name", 50, v => v.Last_Name),
        ("First_Name", 50, v => v.First_Name),
        ("Middle_Name", 50, v => v.Middle_Name),
        ("Suffix", 10, v => v.Suffix),
        ("Date_Of_Birth", 10, v => v.Date_Of_Birth),
        ("Registration_Date", 10, v => v.Registration_Date),
        ("Voter_Status", 25, v => v.Voter_Status),
        ("Party_Affiliation", 1, v => v.Party_Affiliation),
        ("Residential_Address1", 100, v => v.Residential_Address1),
        ("Residential_Address_2_", 100, v => v.Residential_Address_2_),
        ("Residential_City", 50, v => v.Residential_City),
        ("Residential_State", 20, v => v.Residential_State),
        ("Residential_Zip", 5, v => v.Residential_Zip),
        ("Residential_Zip_Plus_4", 4, v => v.Residential_Zip_Plus_4),
        ("Residential_Country", 50, v => v.Residential_Country),
        ("Residential_Postal_Code", 10, v => v.Residential_Postal_Code),
        ("Mailing_Address1", 100, v => v.Mailing_Address1),
        ("Mailing_Address_2_", 100, v => v.Mailing_Address_2_),
        ("Mailing_City", 50, v => v.Mailing_City),
        ("Mailing_State", 20, v => v.Mailing_State),
        ("Mailing_Zip", 5, v => v.Mailing_Zip),
        ("Mailing_Zip_Plus_4", 4, v => v.Mailing_Zip_Plus_4),
        ("Mailing_Country", 50, v => v.Mailing_Country),
        ("Mailing_Postal_Code", 10, v => v.Mailing_Postal_Code),
        ("Career_Center", 80, v => v.Career_Center),
        ("City", 80, v => v.City),
        ("City_School_District", 80, v => v.City_School_District),
        ("County_Court__District", 80, v => v.County_Court__District),
        ("Congressional_District", 2, v => v.Congressional_District),
        ("Court_of_Appeals", 2, v => v.Court_of_Appeals),
        ("Education_Service_Center", 80, v => v.Education_Service_Center),
        ("Exempted_Village_School_District", 80, v => v.Exempted_Village_School_District),
        ("Library_District", 80, v => v.Library_District),
        ("Local_School_District", 80, v => v.Local_School_District),
        ("Municipal_Court_District", 80, v => v.Municipal_Court_District),
        ("Precinct", 80, v => v.Precinct),
        ("Precinct_Code_", 20, v => v.Precinct_Code_),
        ("State_Board_of_Education", 2, v => v.State_Board_of_Education),
        ("State_Representative_District_", 2, v => v.State_Representative_District_),
        ("State_Senate_District", 2, v => v.State_Senate_District),
        ("Township", 100, v => v.Township),
        ("Village", 100, v => v.Village),
        ("Ward", 100, v => v.Ward)
    ];

    public static void ClearData(string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        ClearData(connection);
    }

    internal static void ClearData(SqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var command = new SqlCommand(
            "TRUNCATE TABLE staging.OhioVoterLoad; TRUNCATE TABLE staging.OhioVoterElectionRecord; " +
            "TRUNCATE TABLE staging.OhioVoterElectionCount; TRUNCATE TABLE staging.OhioElections;",
            connection, transaction);
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public static void AddElectionsToDb(ElectionData elections, string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        AddElectionsToDb(elections, connection);
    }

    internal static void AddElectionsToDb(ElectionData elections, SqlConnection connection)
    {
        using var table = CreateElectionTable(elections);
        using var transaction = connection.BeginTransaction();
        WriteTable(table, connection, transaction);
        transaction.Commit();
    }

    public static void AddVoterDataToDb(List<LineProcessor> voters, string connectionString)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        AddVoterDataToDb(voters, connection);
    }

    internal static void AddVoterDataToDb(List<LineProcessor> voters, SqlConnection connection)
    {
        using var voterTable = CreateVoterTable(voters);
        using var historyTable = CreateHistoryTable(voters);
        using var countTable = CreateCountTable(voters);
        using var transaction = connection.BeginTransaction();
        WriteTable(voterTable, connection, transaction);
        WriteTable(historyTable, connection, transaction);
        WriteTable(countTable, connection, transaction);
        transaction.Commit();
    }

    internal static DataTable CreateVoterTable(List<LineProcessor> voters)
    {
        var table = new DataTable("staging.OhioVoterLoad");
        AddStringColumn(table, "SOS_Voter_Id", 13).AllowDBNull = false;
        foreach (var column in VoterColumns)
            AddStringColumn(table, column.Name, column.Length);

        foreach (var voter in voters)
        {
            var row = table.NewRow();
            row[0] = voter.VoterId;
            for (int i = 0; i < VoterColumns.Length; i++)
                row[i + 1] = (object?)VoterColumns[i].Value(voter.DataDetails) ?? DBNull.Value;
            table.Rows.Add(row);
        }
        return table;
    }

    internal static DataTable CreateHistoryTable(List<LineProcessor> voters)
    {
        var table = new DataTable("staging.OhioVoterElectionRecord");
        AddStringColumn(table, "SOS_Voter_Id", 13).AllowDBNull = false;
        AddStringColumn(table, "ElectionName", 50);
        AddStringColumn(table, "VoterRegisteredAs", 2);
        foreach (var voter in voters)
            foreach (var record in voter.VoterHistoricalData)
                table.Rows.Add(voter.VoterId, record.Key, record.Value);
        return table;
    }

    internal static DataTable CreateCountTable(List<LineProcessor> voters)
    {
        var table = new DataTable("staging.OhioVoterElectionCount");
        AddStringColumn(table, "SOS_Voter_Id", 13).AllowDBNull = false;
        table.Columns.Add("Registration_Date", typeof(DateTime)).AllowDBNull = false;
        table.Columns.Add("NumberOfElectionRecords", typeof(int)).AllowDBNull = false;
        foreach (var voter in voters)
        {
            if (voter.RegistrationDate == DateOnly.MinValue &&
                (!DateOnly.TryParse(voter.DataDetails?.Registration_Date?.Replace("\"", ""), out DateOnly sourceDate)
                 || sourceDate != DateOnly.MinValue))
            {
                throw new InvalidDataException("Cannot load a voter with a missing or invalid registration date.");
            }

            table.Rows.Add(voter.VoterId, voter.RegistrationDate.ToDateTime(TimeOnly.MinValue), voter.VoterHistoricalData.Count);
        }
        return table;
    }

    internal static DataTable CreateElectionTable(ElectionData elections)
    {
        var table = new DataTable("staging.OhioElections");
        AddStringColumn(table, "ElectionName", 50);
        table.Columns.Add("ElectionDate", typeof(DateTime));
        AddStringColumn(table, "ElectionType", 50);
        foreach (var election in elections)
            table.Rows.Add(election.ElectionName, election.ElectionDate.ToDateTime(TimeOnly.MinValue), election.ElectionType);
        return table;
    }

    private static DataColumn AddStringColumn(DataTable table, string name, int length)
    {
        var column = table.Columns.Add(name, typeof(string));
        column.MaxLength = length;
        return column;
    }

    private static void WriteTable(DataTable table, SqlConnection connection, SqlTransaction transaction)
    {
        if (table.Rows.Count == 0) return;
        using var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.TableLock | SqlBulkCopyOptions.CheckConstraints, transaction)
        {
            DestinationTableName = table.TableName,
            BatchSize = VoterBatchSize,
            BulkCopyTimeout = 120
        };
        foreach (DataColumn column in table.Columns)
            bulkCopy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        bulkCopy.WriteToServer(table);
    }
}
