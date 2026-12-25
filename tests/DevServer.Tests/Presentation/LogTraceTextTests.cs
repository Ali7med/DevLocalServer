using DevServer.App.Presentation;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>Which lines of a log belong to the entry before them.</summary>
public sealed class LogTraceTextTests
{
    [Theory]
    [InlineData("[2026-12-24 10:00:00] local.ERROR: x {\"exception\":\"[object] (E(code: 0): x at a.php:5)", "[stacktrace]", "#0 a.php(9): f()", "#1 {main}", "", "[previous exception] [object] (E: y at b.php:1)", "[stacktrace]", "#0 {main}", "\"} ")]
    [InlineData("[24-Dec-2026 10:00:00 UTC] PHP Fatal error:  Uncaught Error: x in a.php:5", "Stack trace:", "#0 {main}", "  thrown in a.php on line 5")]
    [InlineData("[24-Dec-2026 10:00:00 UTC] PHP Warning:  x in a.php on line 5", "[24-Dec-2026 10:00:00 UTC] PHP Stack trace:", "[24-Dec-2026 10:00:00 UTC] PHP   1. {main}() a.php:0")]
    [InlineData("Error: x", "    at run (D:\\shop\\a.js:1:2)", "    at node:internal/main:5:1")]
    public void A_stack_trace_of_the_common_programs_is_one_with_its_error(params string[] lines)
    {
        var inTrace = false;

        foreach (var line in lines.Skip(1))
        {
            inTrace = LogTraceText.IsPart(line, inTrace);
            Assert.True(inTrace, line);
        }

        Assert.False(LogTraceText.IsPart("[2026-12-24 10:00:01] local.INFO: next", inTrace));
        Assert.False(LogTraceText.IsPart(lines[0], inTrace: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  an indented line of a message")]
    [InlineData("\"} ")]
    public void Without_one_nothing_is_taken_for_it(string line) => Assert.False(LogTraceText.IsPart(line, inTrace: false));
}
