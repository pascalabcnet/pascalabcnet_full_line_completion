using System.Text.Json;
using FullLineCompletion.Tests.TestSupport;
using Xunit;

namespace FullLineCompletion.Tests.Setup;

public class ProgressReporterTests
{
    private static List<JsonElement> ParseEvents(string output) =>
        ConsoleScope.Lines(output)
            .Select(line =>
            {
                using var document = JsonDocument.Parse(line);
                return document.RootElement.Clone();
            })
            .ToList();

    [Fact]
    public void Stage_InJsonMode_WritesStageEvent()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(true);

        reporter.Stage("llama", "Downloading llama.cpp b9999");

        var events = ParseEvents(console.Output);
        var stage = Assert.Single(events);
        Assert.Equal("stage", stage.GetProperty("event").GetString());
        Assert.Equal("llama", stage.GetProperty("stage").GetString());
        Assert.Equal("Downloading llama.cpp b9999", stage.GetProperty("message").GetString());
    }

    [Fact]
    public void ReportBytes_InJsonMode_WritesProgressEventWithTotal()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(true);

        reporter.ReportBytes("model", 1024, 2048);

        var progress = Assert.Single(ParseEvents(console.Output));
        Assert.Equal("progress", progress.GetProperty("event").GetString());
        Assert.Equal("model", progress.GetProperty("stage").GetString());
        Assert.Equal(1024, progress.GetProperty("received").GetInt64());
        Assert.Equal(2048, progress.GetProperty("total").GetInt64());
    }

    [Fact]
    public void ReportBytes_InJsonMode_WritesNullTotal_WhenUnknown()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(true);

        reporter.ReportBytes("llama", 512, null);

        var progress = Assert.Single(ParseEvents(console.Output));
        Assert.Equal(JsonValueKind.Null, progress.GetProperty("total").ValueKind);
    }

    [Fact]
    public void Done_InJsonMode_WritesDoneEvent()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(true);

        reporter.Done("/install/fullline-setup.json");

        var done = Assert.Single(ParseEvents(console.Output));
        Assert.Equal("done", done.GetProperty("event").GetString());
        Assert.Equal("/install/fullline-setup.json", done.GetProperty("config").GetString());
    }

    [Fact]
    public void Stage_InHumanMode_WritesPlainMessage()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(false);

        reporter.Stage("llama", "Downloading llama.cpp b9999");

        Assert.Equal(new[] { "Downloading llama.cpp b9999" }, ConsoleScope.Lines(console.Output));
    }

    [Fact]
    public void ReportBytes_InHumanMode_PrintsProgressInMegabytes()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(false);

        reporter.ReportBytes("model", 1024, 100L * 1024 * 1024);

        Assert.Equal(new[] { "  0 MB / 100 MB" }, ConsoleScope.Lines(console.Output));
    }

    [Fact]
    public void ReportBytes_InHumanMode_StaysSilent_WhenTotalIsUnknown()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(false);

        reporter.ReportBytes("model", 1024, null);

        Assert.Equal(string.Empty, console.Output);
    }

    [Fact]
    public void Done_InHumanMode_WritesNothing()
    {
        using var console = new ConsoleScope();
        var reporter = new global::ProgressReporter(false);

        reporter.Done("/install/fullline-setup.json");

        Assert.Equal(string.Empty, console.Output);
    }
}
