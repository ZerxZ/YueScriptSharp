using Xunit;
using YueScriptSharp.Generators;

namespace YueScriptSharp.Tests;

public sealed class NamingConverterTests
{
    [Theory]
    [InlineData("MaxHP", "max_hp")]
    [InlineData("GetHTTPResponse", "get_http_response")]
    [InlineData("HTTPServer", "http_server")]
    [InlineData("XMLHttpRequest", "xml_http_request")]
    [InlineData("SimpleProperty", "simple_property")]
    [InlineData("HP", "hp")]
    [InlineData("A", "a")]
    [InlineData("already_snake_case", "already_snake_case")]
    [InlineData("Player2Score", "player2_score")]
    [InlineData("GetIPAddress", "get_ip_address")]
    [InlineData("UserID", "user_id")]
    [InlineData("", "")]
    public void ToSnakeCase_ConvertsIdentifiersAccurately(string input, string expected)
    {
        Assert.Equal(expected, NamingConverter.ToSnakeCase(input));
    }
}
