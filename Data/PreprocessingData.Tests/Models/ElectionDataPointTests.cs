using FluentAssertions;
using NUnit.Framework;
using PreprocessingData;

namespace PreprocessingData.Tests.Models;

public class ElectionDataPointTests
{
    [Test]
    public void Constructor_IsoDateHeader_ParsesElectionMetadata()
    {
        // Arrange
        const string electionName = "Primary-2024-11-03";
        const string electionType = "Primary";
        var expected = new
        {
            ElectionName = electionName,
            ElectionType = electionType,
            ElectionDate = new DateOnly(2024, 11, 3)
        };

        // Act
        var actual = new ElectionDataPoint(electionName);

        // Assert
        actual.Should().BeEquivalentTo(expected);
    }

    [Test]
    public void Constructor_HeaderWithoutValidDate_ThrowsArgumentException()
    {
        // Arrange
        const string malformedHeader = "Primary-not-a-date";
        const string expectedMessage = "Election header must contain an election type and a valid date.";

        // Act
        Action act = () => new ElectionDataPoint(malformedHeader);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage($"{expectedMessage}*");
    }

    [Test]
    public void Constructor_EmptyHeader_ThrowsArgumentException()
    {
        // Arrange
        const string emptyHeader = "";
        const string expectedMessage = "Election header must contain an election type and a valid date.";

        // Act
        Action act = () => new ElectionDataPoint(emptyHeader);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage($"{expectedMessage}*");
    }
}
