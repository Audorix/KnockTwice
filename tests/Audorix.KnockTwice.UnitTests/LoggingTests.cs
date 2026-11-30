using System.Text.Json;
using Audorix.KnockTwice.Api.Hosting;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Templates;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Serilog setup: levels from <c>Logging:LogLevel</c>, the JSON and text console formats.</summary>
public sealed class LoggingTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Trace", LogEventLevel.Verbose)]
    [InlineData("debug", LogEventLevel.Debug)]
    [InlineData("Information", LogEventLevel.Information)]
    [InlineData("Warning", LogEventLevel.Warning)]
    [InlineData("Error", LogEventLevel.Error)]
    [InlineData("Critical", LogEventLevel.Fatal)]
    public void Standard_level_names_map_to_serilog_levels(string name, LogEventLevel expected) =>
        Assert.Equal(expected, ChatXLogging.ToSerilog(name));

    [Fact]
    public void Unknown_level_names_are_ignored_and_none_writes_nothing() =>
        Assert.Equal((null, true), (ChatXLogging.ToSerilog("Loud"), ChatXLogging.ToSerilog("None") > LogEventLevel.Fatal));

    [Fact]
    public void Levels_come_from_the_standard_logging_keys()
    {
        var sink = new CollectingSink();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Audorix.KnockTwice"] = "Debug",
            ["Logging:LogLevel:Noisy"] = "None",
            ["Logging:Console:FormatterName"] = "simple",
        }).Build();
        using var logger = ChatXLogging.Configure(new LoggerConfiguration(), configuration).WriteTo.Sink(sink).CreateLogger();

        logger.ForContext(Constants.SourceContextPropertyName, "Audorix.KnockTwice.Support").Debug("kept");
        logger.ForContext(Constants.SourceContextPropertyName, "Microsoft.AspNetCore.Routing").Information("dropped");
        logger.ForContext(Constants.SourceContextPropertyName, "Microsoft.AspNetCore.Routing").Warning("kept too");
        logger.ForContext(Constants.SourceContextPropertyName, "Noisy").Fatal("dropped as well");

        Assert.Equal(["kept", "kept too"], sink.Events.Select(e => e.RenderMessage(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Json_lines_carry_the_plain_message_its_values_and_the_trace_id()
    {
        var line = Render(ChatXLogging.JsonTemplate, "Setup code {SetupCode} for {Count} site(s).", "ABCD-EFGH-JKLM", 2);
        using var json = JsonDocument.Parse(line);
        var root = json.RootElement;
        Assert.Equal("Setup code ABCD-EFGH-JKLM for 2 site(s).", root.GetProperty("Message").GetString());
        Assert.Equal(("Warning", "Audorix.KnockTwice.Startup"), (root.GetProperty("Level").GetString(), root.GetProperty("Category").GetString()));
        Assert.Equal("ABCD-EFGH-JKLM", root.GetProperty("Properties").GetProperty("SetupCode").GetString());
        Assert.Equal(2, root.GetProperty("Properties").GetProperty("Count").GetInt32());
        Assert.False(root.GetProperty("Properties").TryGetProperty("SourceContext", out _));
        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", root.GetProperty("TraceId").GetString());
        Assert.EndsWith("Z", root.GetProperty("Timestamp").GetString(), StringComparison.Ordinal);
        Assert.EndsWith("\n", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_lines_are_single_line_with_the_plain_message() =>
        Assert.Equal($"{At:HH:mm:ss} WRN Audorix.KnockTwice.Startup: Setup code ABCD-EFGH-JKLM for 2 site(s).",
            Render(ChatXLogging.TextTemplate, "Setup code {SetupCode} for {Count} site(s).", "ABCD-EFGH-JKLM", 2).TrimEnd());

    [Fact]
    public void The_raw_request_path_from_the_request_scope_is_not_logged()
    {
        var sink = new CollectingSink();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:Console:FormatterName"] = "simple" }).Build();
        using var logger = ChatXLogging.Configure(new LoggerConfiguration(), configuration).WriteTo.Sink(sink).CreateLogger();
        logger.ForContext("RequestPath", "/api/v1/widget/visitor?email=dora@example.org").ForContext("RoutePattern", "/api/v1/widget/visitor").Information("done");
        var properties = Assert.Single(sink.Events).Properties;
        Assert.False(properties.ContainsKey("RequestPath"));
        Assert.True(properties.ContainsKey("RoutePattern"));
    }

    [Theory]
    [InlineData("/health/ready", 503, false, LogEventLevel.Debug)]
    [InlineData("/health/live", 200, false, LogEventLevel.Debug)]
    [InlineData("/health/ready", 500, true, LogEventLevel.Error)]
    [InlineData("/api/v1/conversations", 503, false, LogEventLevel.Error)]
    [InlineData("/api/v1/conversations", 500, true, LogEventLevel.Error)]
    [InlineData("/api/v1/conversations", 404, false, LogEventLevel.Information)]
    [InlineData("/healthy-looking/path", 503, false, LogEventLevel.Error)]
    public void Request_lines_are_errors_for_server_failures_but_health_checks_stay_at_debug(string path, int status, bool threw, LogEventLevel expected)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;
        Assert.Equal(expected, ChatXLogging.RequestLevel(context, threw ? new InvalidOperationException("boom") : null));
    }

    private static string Render(string template, string messageTemplate, params object[] values)
    {
        var parser = new Serilog.Parsing.MessageTemplateParser();
        var parsed = parser.Parse(messageTemplate);
        var names = parsed.Tokens.OfType<Serilog.Parsing.PropertyToken>().Select(t => t.PropertyName).ToArray();
        var properties = names.Select((n, i) => new LogEventProperty(n, new ScalarValue(values[i])))
            .Append(new LogEventProperty(Constants.SourceContextPropertyName, new ScalarValue("Audorix.KnockTwice.Startup")));
        var logEvent = new LogEvent(At, LogEventLevel.Warning, null, parsed, properties,
            System.Diagnostics.ActivityTraceId.CreateFromString("4bf92f3577b34da6a3ce929d0e0e4736"), System.Diagnostics.ActivitySpanId.CreateFromString("00f067aa0ba902b7"));
        using var writer = new StringWriter();
        new ExpressionTemplate(template).Format(logEvent, writer);
        return writer.ToString();
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
