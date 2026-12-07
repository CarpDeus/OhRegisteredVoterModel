using FluentAssertions;
using NUnit.Framework;
using PreprocessingData;

namespace PreprocessingData.Tests.Services;

public class FileProcessorTests
{
    [Test]
    public void ArrayToPipeDelimitedString_MixedQuotedFields_QuotesUnquotedFields()
    {
        // Arrange
        string[] fields = ["voter-123", "\"already quoted\""];
        const string expected = "\"voter-123\"|\"already quoted\"";

        // Act
        string actual = FileProcessor.ArrayToPipeDelimitedString(fields);

        // Assert
        actual.Should().Be(expected);
    }

    [Test]
    public void ArrayToPipeDelimitedString_EmptyArray_ReturnsEmptyString()
    {
        // Arrange
        string[] fields = [];
        const string expected = "";

        // Act
        string actual = FileProcessor.ArrayToPipeDelimitedString(fields);

        // Assert
        actual.Should().Be(expected);
    }
}
