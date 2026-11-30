# Phase 62: Logging with Serilog

Added to Release 2 for the pilot: when real agents and visitors use the support desk, problems have
to be found from the server log. The API now logs through [Serilog](https://serilog.net/).

## Delivered

- **One logger for every mode.** The setup wizard, the API and the `migrate` and `grant-role`
  commands all log through Serilog, configured from the same settings. Each host gets its own
  logger (not Serilog's global one), because setup restarts into the API host in the same process.
- **Console output** (standard output, for Docker, systemd and log collectors):
  - `json` (production default): one JSON object per line with `Timestamp` (UTC), `Level`,
    `Category`, `Message` (the plain text), `Exception`, `TraceId`, `SpanId` and `Properties` (the
    message's values, for example `Count` or `SetupCode`, and the request and connection ids);
  - `simple` (development default): `12:04:07 INF Category: message`.
- **Levels** come from the standard `Logging:LogLevel` keys, so existing settings keep working.
- **Request log.** One line per request: `HTTP GET /api/v1/conversations/{conversationId:guid}
  responded 401 in 32.4 ms`. Server errors are logged at `Error`, health checks at `Debug`.
  `Logging:Requests:Enabled=false` switches it off.
- **Finding a reported error.** The `TraceId` of a request's log lines is the middle part of the
  `traceId` an error response carries (`00-<TraceId>-<span>-00`).
- **Optional log file.** The `Serilog` section can add the bundled rolling file sink, for example
  in the Docker data volume (see [Logging](../development/configuration.md#logging)).
- **Nothing from the request text.** Requests are named by method and route template only: the
  raw path that ASP.NET Core adds to its request scope is removed from every log line, and
  unknown HTTP methods are logged as `OTHER`.
- **Packages:** `Serilog.AspNetCore` 10.0.0 (with the console and file sinks and configuration
  support) and `Serilog.Expressions` 5.1.0 for the JSON and text formats.

## Changed for operators

- The JSON field names changed (`Level` instead of `LogLevel`, `Properties` instead of `State`
  and `Scopes`); log queries or alerts on the old names need updating.
- `Logging:Console:FormatterOptions` no longer applies; `Logging:Console:FormatterName` still
  chooses `json` or `simple`.

## Not in this phase

- Sending logs, traces or metrics to a collector (OpenTelemetry, Seq and others). Standard output
  is collected by the container platform; a collector can be added once the pilot shows what is
  needed.

## Validation

- New unit tests (`LoggingTests`): level names, levels per category including `None`, the JSON
  and text lines (plain message, values as properties, trace id, UTC time), and that the raw
  request path is dropped.
- Checked on a running API (Production settings, SQLite): JSON lines for start-up and requests,
  request lines with route templates for a matched, an unauthorized and an unknown address, no
  query string or injected text in the log, health checks only at `Debug`, and a daily log file
  through the `Serilog` section.
- The command-line tests (`migrate`, `grant-role`, setup code in the log) and the full unit,
  architecture and integration suites (SQLite and PostgreSQL 18).
