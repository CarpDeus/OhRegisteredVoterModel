using System.Globalization;

namespace PreprocessingData
{

    public class ElectionData : List<ElectionDataPoint> { }

    public class ElectionDataPoint
    {
        public DateOnly ElectionDate { get; set; }
        public string ElectionName { get; set; }
        public string ElectionType { get; set; }

        public ElectionDataPoint(string columnHeader)
        {
            const string errorMessage = "Election header must contain an election type and a valid date.";
            if (string.IsNullOrWhiteSpace(columnHeader))
            {
                throw new ArgumentException(errorMessage, nameof(columnHeader));
            }

            int separatorIndex = columnHeader.IndexOf('-');
            if (separatorIndex <= 0 ||
                string.IsNullOrWhiteSpace(columnHeader[..separatorIndex]) ||
                separatorIndex == columnHeader.Length - 1 ||
                !DateOnly.TryParse(
                    columnHeader[(separatorIndex + 1)..],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly electionDate))
            {
                throw new ArgumentException(errorMessage, nameof(columnHeader));
            }

            ElectionName = columnHeader;
            ElectionDate = electionDate;
            ElectionType = columnHeader[..separatorIndex];
        }

    }
}

