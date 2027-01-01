# MCP C# SDK 2.3.0: developer notes (verified)

Verification history:

- **Baseline (2026-10-22):** development machine with .NET SDK 10.0.402, `ModelContextProtocol` 2.3.0 (with
  `ModelContextProtocol.Core` 2.3.0 and `Microsoft.Extensions.AI.Abstractions` 10.11.0), `Microsoft.Extensions.Hosting`
  10.0.13, `net10.0-windows`. Method: the SDK XML docs, then throwaway probe servers driven by a Python stdio JSON-RPC
  client. Both protocol styles were exercised: `initialize` (revision 2025-06-18) and `server/discover` with per-request
  `_meta` (revision 2026-07-28).
- **Update (2026-12-30):** the project moved to .NET 11 (`net11.0-windows`, SDK 11.0.100 pinned in `global.json`) with
  `Microsoft.Extensions.Hosting` 11.0.1.
- **Current repository:** version 0.1.4 (`Directory.Build.props`), `net11.0-windows`, `Microsoft.Extensions.Hosting`
  11.0.1, `ModelContextProtocol` 2.3.0 (`src/SolidWorksMcp.Server/SolidWorksMcp.Server.csproj`). The SDK behaviour below
  is from the 2026-10-22 probes unless marked otherwise; the source pointers describe the current tree.

- **[V]** means verified by a probe. **[D]** means taken from documentation and not re-tested: the Claude API "Define
  tools" page and the Claude Code MCP page (code.claude.com/docs/en/mcp), both read on 2026-10-22.
- The wire-format blocks in §11 and the SDK findings are the verified baseline. The implementation now lives in
  `src/SolidWorksMcp.Server/Hosting/` (and `src/SolidWorksMcp.Server/Program.cs`), so this document points to it rather
  than copying source snapshots.
- Configuration, troubleshooting and known issues are in [`USAGE.md`](USAGE.md#configuration)
  ([configuration](USAGE.md#configuration), [troubleshooting](USAGE.md#troubleshooting),
  [known issues](USAGE.md#known-issues)).

---

## 0. What this changes in DESIGN.md

Section numbers in the last column refer to [`DESIGN.md`](DESIGN.md); "this doc" references inside the other columns
are to sections of this file.

| # | Finding | Consequence | DESIGN |
|---|---|---|---|
| 1 | The SDK prefixes `McpException` text with `An error occurred invoking '<tool>': `. Every other exception, `SwException` included, becomes the bare `An error occurred invoking '<tool>'.` with no detail. [V] | Don't convert to `McpException`. One `AddCallToolFilter` maps exceptions to `CallToolResult { IsError = true }` with the code as a true prefix (§4). | §3.5, §6.2 |
| 2 | Argument-binding failures (missing, wrong type, bad enum) also give the generic message. Unknown or misspelled argument names are **silently ignored**, so the default is used. `null` for an optional `double`/`bool` is an error. [V] | The same filter pre-validates names, treats `null` as "use the default", and names the failing argument (§4). | §3.5, §4 |
| 3 | Tool calls run **concurrently** on MTA thread-pool threads. A quick call is answered while two blocking calls run. [V] Claude Code moves calls running longer than 2 min to a background task, and Claude keeps issuing calls. [D] | Confirms the §3.2 design: every COM call goes through the STA queue, `dialog_*`/`sw_status` can bypass it, and the queue needs `BUSY` semantics. The STA thread **must** be `IsBackground = true` (§2). | §3.2 |
| 4 | Tool-class instances are created **per call** and disposed after each call. Registering the class with `AddSingleton` changes nothing. [V] | State lives only in DI singletons (`SwSession`). Services that tool classes create (§7.1) must be stateless. Never dispose injected singletons in a tool's `Dispose`. | §3.1, §7.1 |
| 5 | Only explicitly assigned annotation properties are emitted. `ReadOnly = true` alone yields `{readOnlyHint:true}`. Clients assume `destructive` and `openWorld` are true when absent. [V] | Set all four hints on every tool, `OpenWorld = false` included. Assert it in the catalog check and contract test (§9). | §4, §6.2 |
| 6 | Enums are strings with C# names (`"SketchSegment"`) by default. [V] | DESIGN uses snake_case (`"sketch_segment"`, `"through_all"`): use a global converter with `Insert(0)`, not `Add` (`McpJson.cs`, §1). | §4 |
| 7 | Duplicate tool names are **silently dropped** (the first registration wins). An invalid name crashes the server at startup. [V] | A catalog check is needed before parallel area work starts (§9). | §7.1 |
| 8 | A `NaN`/`Infinity` anywhere in a result throws during serialization, and the whole result is lost (generic error). [V] | Core maps non-finite doubles to `null`. Don't enable `AllowNamedFloatingPointLiterals` (§3). | §3.13 |
| 9 | This machine's culture is `en-NL`: `$"{1.5}"` renders `1,5` on tool threads. [V] JSON itself is invariant. | Set invariant culture at startup (§1). | L12 |
| 10 | The default host console logger writes to **stdout**, and `Console.WriteLine` in a tool lands on stdout. [V] | Log to stderr only, and add `Console.SetOut(Console.Error)` (safe, because the transport uses the raw stdout stream) (§8). | §3, L17 |
| 11 | On stdin EOF the SDK waits for in-flight calls and does **not** cancel their tokens. [V] On Windows, Claude Code closes stdin and then kills the server's **process tree** after 300 ms. [D] | Preferences changed by an interrupted call are only restored through the §3.10 journal. Launch SLDWORKS.exe through COM activation, never with `Process.Start`: a child process dies with our tree, unsaved work included. This is reasoned, not tested. | §3.3, §3.10 |
| 12 | Claude Code cuts tool descriptions and server instructions at 4,096 chars. Text results over 50,000 chars are saved to a file unless the tool sets `_meta["anthropic/maxResultSizeChars"]`. `isError` text over about 11,000 chars keeps only its first and last 5,000. Images count toward `MAX_MCP_OUTPUT_TOKENS` (25k by default). [D] | `face_list`/`edge_list` need `limit` and filters plus the meta key. Keep error text short and cap candidate lists. `vba_run` can force a human approval with `anthropic/requiresUserInteraction` (§5). | §4.3, §4.14, §9 |
| 13 | The SDK analyzer (an XML-doc → `[Description]` source generator) is blocked by Application Control, which produces warning CS8034. That warning is an error under `TreatWarningsAsErrors`, and it makes descriptions machine-dependent. [V] | Remove the analyzer with an MSBuild target (verified; now in `Directory.Build.targets`). `ExcludeAssets` doesn't work (§1). | §9 |
| 14 | Structured output doubles the payload and reshapes output across protocol revisions. [V] | Keep `UseStructuredContent` off in v1 (§7). | §3.13 |

---

## 1. Host setup [V]

Files named below live in `src/SolidWorksMcp.Server/Hosting/` unless another path is shown; `Program.cs` is in
`src/SolidWorksMcp.Server/`.

- **Analyzer removal:** `Directory.Build.targets` has the `DropMcpSdkAnalyzer` target (before `CoreCompile`) that removes
  the `ModelContextProtocol.Analyzers` analyzer. `ExcludeAssets="analyzers"` on a direct Core reference does not remove
  it (verified). All tools use explicit `[Description]`, so the analyzer is not needed. See
  [`USAGE.md#troubleshooting`](USAGE.md#troubleshooting) for the Smart App Control fallback (`dotnet <dll>`).
- **`Program.cs`** (`src/SolidWorksMcp.Server/Program.cs`): redirects `Console.Out` to stderr (the stdio transport
  writes to the raw stdout stream, so this only catches stray `Console.Write*` calls and keeps the protocol clean),
  sets invariant culture on the current and default threads, handles `--version` (prints the version to stderr),
  `--check-catalog` (§9) and `--tools-md <path>` (writes the generated Markdown tool reference as UTF-8, LF), then
  starts an empty host: `Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = args })` and
  `ServerSetup.Configure(builder)` followed by `RunAsync()`. The empty builder avoids reading `appsettings.json`,
  environment or command-line configuration from the client's working directory, and avoids default logging providers
  (the default console logger writes to stdout). Verified: an idle server exits 0.02 s after stdin closes.
- **`ServerSetup.cs`**:
  - Logging: clears providers; console logger sends every level to stderr and the console provider is filtered to
    Warning and above; `FileLoggerProvider` (from `FileLogger.cs`) writes at `SWMCP_LOG_LEVEL` (default
    `Information`) to `<SWMCP_DATA_DIR>\logs\solidworks-mcp-<yyyyMMdd>.log`, where `SWMCP_DATA_DIR` defaults to
    `%LOCALAPPDATA%\solidworks-mcp` and overrides that default, and keeps 7 days; the `ModelContextProtocol`
    category is filtered to Warning because the SDK logs every request at Information.
  - DI: singletons for `SwOptions` (read from the environment) and `SwSession`. Tool classes are not registered; they
    are created per call (§2).
  - MCP server: `ServerInfo` is `Name = "solidworks-mcp"`, `Title = "SOLIDWORKS"`, `Version` = the assembly
    informational version with any `+…` suffix stripped; `ServerInstructions` is `Instructions.Text`; stdio transport;
    `.WithToolsFromAssembly(typeof(ServerSetup).Assembly, McpJson.Options)` (pass the assembly explicitly: the default
    is the *calling* assembly; `WithTools<T>()` does not accept a static class, use `WithTools([typeof(T)])`).
  - Request filters: `Toolsets.ListFilter` and `Toolsets.CallFilter` (for `SWMCP_TOOLSETS` / `SWMCP_READ_ONLY`;
    `session` is always kept, and a disabled call returns `DISABLED`), then `ToolErrorFilter.Create()` (§4).
  - Schema compaction: a `PostConfigure<McpServerOptions>` runs `SchemaCompactor.Apply` over the collected
    `ToolCollection` once at startup. `SchemaCompactor` drops `EntityRef` field descriptions where the object is
    inlined (they are explained once in `Instructions.Text` rule 4 and `sw_help`), drops `"default": null`, and
    narrows optional nullable types (`["string","null"]` → `"string"`). `ServerSetup.ListedTools(host.Services)`
    returns the compacted tools as served; `Configure(builder, fileLog: false)` is used by the catalog check and
    contract tests.
  - `Instructions.cs` holds the server instruction text (`Instructions.Text`), kept between 500 and 4,096 chars
    (Claude Code cuts instructions at 4,096; a contract test enforces the range).
- **`McpJson.cs`**: one read-only `JsonSerializerOptions` instance for argument binding, input schemas
  and result serialization (the SDK uses the options passed to `WithToolsFromAssembly` for all three). It copies the
  SDK defaults from `McpJsonUtilities.DefaultOptions` (Web/camelCase, case-insensitive properties, `WhenWritingNull`,
  `AllowReadingFromString`, the SDK's enum converter and type-info resolver chain), then:
  - inserts a `JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false)` at index 0
    (`Insert(0)`, because the default converter would win over `Add`), so enums are snake_case strings in schemas,
    inputs and outputs and integers like `1` are rejected;
  - sets `UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow` (unknown fields inside DTOs are an error);
  - sets `RespectRequiredConstructorParameters = true` (a missing member of a positional record is an error, not a
    silent `0`) and `RespectNullableAnnotations = true` (null for a non-nullable member is an error);
  - does not set `AllowNamedFloatingPointLiterals`: it rewrites every number in every input schema into an
    `anyOf` string/number/`"NaN"` union (+22% `tools/list`). Non-finite doubles are mapped to `null` instead.

What the client receives [V]:

- **`initialize`** (2025-06-18): `serverInfo {name,title,version}`, `instructions`, and
  `capabilities {"logging":{}, "tools":{"listChanged":true}}`. The server echoes the requested revision when it
  supports it. Supported revisions are 2024-11-05, 2025-03-26, 2025-06-18, 2025-11-25 and 2026-07-28. [D: SDK docs]
- **`server/discover`** (2026-07-28): `supportedVersions:["2026-07-28"]`, `capabilities` (no `logging`),
  `instructions`, `ttlMs:0`, `cacheScope:"private"`, and `_meta["io.modelcontextprotocol/serverInfo"]`. **Every**
  result on this revision carries that `_meta` serverInfo, about 110 bytes. Claude Code's v2 runtime asks stdio
  servers for 2026-07-28 and uses it when they support it [D], so expect this mode in practice.
- **Without `ServerInfo`** the server reports `{name: <AssemblyName>, version: "0.1.0.0"}`, with no title and no
  instructions.
- Claude Code loads only tool names and server instructions up front, because tool search is on by default, and it
  cuts the instructions at 4,096 chars. [D] The instructions therefore have to say what the server is for, so that
  Claude searches for its tools.
- `Host.CreateEmptyApplicationBuilder` works with the SDK: DI, tools and a clean exit 0.02 s after stdin closes.

---

## 2. Tool classes, DI and lifetimes [V]

- `WithToolsFromAssembly(assembly, options)` registers every `[McpServerTool]` method, static or instance, of every
  `[McpServerToolType]` class. `WithTools<T>()` does not accept a static class (CS0718); use `WithTools([typeof(T)])`
  instead.
- **Instance tool classes**: a new instance is built for every call, with constructor injection from the request
  scope. If the class implements `IDisposable`, it is disposed after every call. This holds even if the class itself
  is registered with `AddSingleton`; that registration is ignored.
- **Lifetimes**: a singleton is the same object for every call. A scoped service is new per call and disposed when the
  call ends (`ScopeRequests` defaults to `true`). A transient is new on every resolution.
- **Parameters that never appear in the schema** and are bound by the SDK: `CancellationToken`,
  `IProgress<ProgressNotificationValue>`, `RequestContext<CallToolRequestParams>` (with `Params.Name`,
  `Params.ProgressToken`, `Services`, `Server`), `McpServer` (with `ClientInfo` and `NegotiatedProtocolVersion`),
  `IServiceProvider` (the request scope), and **any parameter whose type is registered in DI** (for example
  `SwSession` or `ILogger<T>`). Don't register DTO types in DI, or they silently disappear from the schema.
- **Threads**: tools run on thread-pool **MTA** threads, several at a time. COM objects must never be touched in a
  tool method. Queue the work onto the STA thread instead (current implementation: `SwSession` in
  `src/SolidWorksMcp.Core/SwSession.cs`; see DESIGN §3.2).
- A singleton's constructor runs on first resolution, which is inside the first tool call that needs it. Keep it
  trivial and connect lazily (DESIGN §3.3). If it throws, that call gets an `INTERNAL` error.
- The STA thread must be `IsBackground = true`. Measured: with a foreground thread asleep, the process stayed alive
  14.7 s after stdin closed; with `IsBackground = true` it exited in 0.03 s.

Current tool classes to use as patterns are under `src/SolidWorksMcp.Server/Tools/` (for example
`InspectTools.cs`, `AutomationTools.cs`, `SessionTools.cs`).

---

## 3. Parameters and the generated JSON Schema [V]

The SDK generates schemas from the same `McpJson.Options` used for binding and results. The current server runs
`SchemaCompactor` once at startup (§1), so the served schema is slightly smaller than the raw SDK output; use
`solidworks-mcp --tools-md <path>` or `tools/list` to inspect the actual catalog. Verified SDK behaviour:

| Topic | Behaviour |
|---|---|
| Parameter names | The C# parameter name **verbatim**, with no naming policy (`DepthMM2` stays `DepthMM2`). Argument lookup is **case-sensitive**: `DepthMm` does not bind to `depthMm`. |
| DTO property names | camelCase (Web policy). `[JsonPropertyName]` is respected. Nested keys bind **case-insensitively** (`"ID"`, `"AT"` work). |
| Unknown names | With SDK defaults (`UnmappedMemberHandling.Skip`), unknown top-level arguments and unknown nested keys are **silently ignored**. Current `McpJson` sets `Disallow` for DTOs, so an unknown nested key becomes a `JsonException` → `INVALID_ARGUMENT`; `ToolErrorFilter` itself rejects unknown top-level argument names with a suggestion (§4). |
| `required` (top level) | Every parameter **without a C# default**, nullable or not: `string? x` and `double? y` without a default are required. |
| `required` (nested) | Comes from the C# `required` keyword, `[Required]`, or a positional-record parameter without a default. A plain non-nullable property is **not** required. |
| Nullability | Top-level NRT is honoured in the schema (`string` versus `["string","null"]`). Nested reference types are **always** `["string","null"]` / `["object","null"]`; `RespectNullableAnnotations` changes binding, not the schema. `SchemaCompactor` later narrows optional nullable properties. |
| Positional records | A missing member such as `z` of `Vec3(X,Y,Z)` is silently `0` unless `RespectRequiredConstructorParameters = true`, which makes it an error (current `McpJson` sets it). |
| Arrays | `double[]` gives `{"type":"array","items":{"type":"number"}}`. `double[][]` and `List<T>` work. A scalar, or `"[1,2,3]"` as a string, is a binding error. |
| Enums | By default: strings with the C# names, input case-insensitive, **integers accepted** (`1` becomes `Edge`), snake input rejected. With `McpJson`: snake_case everywhere, PascalCase input still accepted, integers rejected. `[JsonStringEnumMemberName("x")]` is honoured, and the C# name is then rejected. The global options converter **overrides** a type-level `[JsonConverter]`. |
| Defaults | Emitted as `"default"`: an enum default appears as its string, and a null default as `"default":null`. `SchemaCompactor` drops null defaults. |
| `[Description]` | On the method it becomes the tool description; a tool without one gets `"description":""`. On parameters and DTO properties it is used directly, and on positional-record parameters it works **without** a `property:` target. |
| Data annotations | `[Range]` emits `minimum`/`maximum` and `[Length]` emits `minItems`/`maxItems` (use `property:` on records). They are **not enforced**: `count=0` and `[1,2]` were accepted. Validate in code. |
| Numbers | `"12.5"` binds to `double` (`AllowReadingFromString`), but `"true"` does not bind to `bool`. `AllowNamedFloatingPointLiterals` rewrites every number schema into `anyOf[{type:[string,number],pattern},{enum:[NaN,Infinity,-Infinity]}]`, so don't set it. |
| `null` values | `null` for `double x = 1.5` is a binding error. `null` for a non-nullable `string` parameter is passed into the method. The filter in §4 handles both. |
| Text encoding | Output JSON escapes non-ASCII (`\u00D8`) and is therefore pure ASCII. Raw UTF-8 input decodes correctly (`ü Ø ² –` round-trip). The console code page doesn't matter. |

---

## 4. Results and errors [V]

| Tool returns | Wire result |
|---|---|
| POCO, record, anonymous type, `Task<T>` | One text block holding **compact** JSON, with camelCase properties, nulls omitted and enums as strings, using the tool's serializer options. |
| `string` | One text block, verbatim. |
| `null`, `void` | `"content": []` |
| `JsonNode` / `JsonElement` | One text block holding that JSON. |
| `ContentBlock`, `IEnumerable<ContentBlock>` | Exactly as given. |
| `CallToolResult` | Verbatim. `IsError` is `bool?` and `StructuredContent` is `JsonElement?`. |

Images: `ImageContentBlock.FromBytes(pngBytes, "image/png")` produces `{"type":"image","data":"<base64>","mimeType":"image/png"}`.
`ImageContentBlock.Data` is a `ReadOnlyMemory<byte>` holding base64 UTF-8, so don't assign `Convert.ToBase64String`
output to it. Claude Code shows PNG/JPEG/GIF/WebP inline (possibly scaled down) and also saves the original file. [D]

| Situation | Without a filter | With `ToolErrorFilter` |
|---|---|---|
| `throw new McpException("ENTITY_NOT_FOUND: …")` | `isError`, `An error occurred invoking 'x': ENTITY_NOT_FOUND: …` (the message of an inner exception is dropped) | the message verbatim |
| `SwException` or any other exception | `isError`, `An error occurred invoking 'x'.` (the detail appears only in the stderr log) | `CODE: message Hint: hint` / `INTERNAL: Type: message` |
| `McpProtocolException(msg, code)` | a **JSON-RPC error** `{code,message}`, not a tool result. Never throw it from tools. | rethrown |
| unknown tool name | JSON-RPC error `-32602 Unknown tool: 'x'` (the filter runs with `MatchedPrimitive == null`) | rethrown |
| missing required argument | generic message | `INVALID_ARGUMENT: missing required argument(s): depthMm.` |
| wrong type or bad enum | generic message | `INVALID_ARGUMENT: argument 'edges[0].type' is invalid: got "edg"; expected {"type":["string","null"],"enum":["face","edge",…]}.` |
| misspelled or miscased argument | **ignored**, so the default is used | `INVALID_ARGUMENT: unknown argument 'radius_mm' for tool 'feature_fillet'. Did you mean 'radiusMm'? Valid arguments: edges, radiusMm, tangentPropagation.` |
| `null` for an optional argument | binding error for value types | treated as "use the default" |
| `null` for a required non-nullable argument | `null` reaches the method (`string`) | `INVALID_ARGUMENT: argument 'edges' must not be null (expected array).` |
| `NaN` in the result | generic message, and the result is lost | `INTERNAL: ArgumentException: .NET number values such as positive and negative infinity cannot be written …` |
| client sent `notifications/cancelled` | no response is sent (per spec) | rethrown, still no response |

The filter receives every exception raw: from the tool, from argument binding and from result serialization. That
makes it the single place to implement the error model in DESIGN §3.5.

**Current implementation** — `src/SolidWorksMcp.Server/Hosting/ToolErrorFilter.cs` (`ToolErrorFilter.Create()`):

- One `AddCallToolFilter` wraps every tool call (including unknown tool names, where `MatchedPrimitive == null`).
- Before calling the tool it mutates the mutable `ctx.Params.Arguments`: removes `null` values for parameters with
  C# defaults (so the default applies), rejects unknown argument names (with a "Did you mean" suggestion when
  underscore/case-insensitive matching finds one), rejects `null` for a required non-nullable argument, and reports
  missing required arguments.
- Exception mapping: `McpProtocolException` and cancellation `OperationCanceledException` are rethrown;
  `SwException` → `CODE: message Hint: hint`; `McpException` → its message verbatim; `JsonException` →
  `INVALID_ARGUMENT` with the failing argument re-bound and located against the schema; anything else → `INTERNAL:
  Type: message`, logged with the exception. Error text is clipped to 4,000 chars in the current filter.
- It also logs each call's result and duration at Information, and logs failed `SwException` messages.
- `ProtocolTool.InputSchema` and `Metadata[0]` (the `MethodInfo`) are available in the filter through
  `ctx.MatchedPrimitive as McpServerTool`.
- When the filter catches an exception the SDK logs nothing, so the filter logs `INTERNAL` itself. Exceptions it
  rethrows are logged by the SDK at Error, with a stack trace.
- Keep error text well below Claude Code's ~11,000-char truncation. In `ENTITY_AMBIGUOUS`, list a few candidates
  rather than all of them. [D]

---

## 5. Annotations and `_meta` [V]

| Attribute | Emitted in `tools/list` |
|---|---|
| none of `ReadOnly`/`Destructive`/`Idempotent`/`OpenWorld`/`Title` | no `annotations` key at all |
| `ReadOnly = true` | `{"readOnlyHint":true}` only |
| `Title = "Fillet edges"` | top-level `"title"` **and** `annotations.title` |
| all four set | all four hints, exactly as set |

- The attribute's getters default to `Destructive = true`, `OpenWorld = true`, `Idempotent = false` and
  `ReadOnly = false`, but a value is **emitted only when it is assigned**. Clients assume `destructiveHint` and
  `openWorldHint` are true when they are absent. SOLIDWORKS is a closed world, so set `OpenWorld = false` everywhere
  except `vba_run` (which is `OpenWorld = true` and carries `anthropic/requiresUserInteraction`).
- `[McpMeta(name, value)]` comes in `string`, `double` and `bool` overloads and can be repeated. Each one becomes a key
  in the tool's `_meta`. Claude Code reads three keys [D]:
  - `"anthropic/maxResultSizeChars"`, a number up to 500,000. It raises the 50,000-char threshold at which a text
    result is moved to a file. Used on `feature_list`, `face_list`, `edge_list` and `vertex_list`; each still
    provides `limit`/filters.
  - `"anthropic/requiresUserInteraction"`, `true`. Claude Code then prompts on every call, even in bypass modes.
    Used on `vba_run` (DESIGN §4.14, §9 risk).
  - `"anthropic/alwaysLoad"`, `true`. The tool loads up front instead of through tool search. Used on `sw_status`
    only.

---

## 6. Progress, cancellation, concurrency and shutdown [V]

- **Progress**: `progress.Report(new ProgressNotificationValue { Progress = i, Total = n, Message = "solve" })`
  produces `notifications/progress {progressToken, progress, total, message}`, but **only** when the request carried
  `_meta.progressToken`. Without a token, reports are silently dropped. `Progress` and `Total` are `float`. To send
  progress from elsewhere, for example the dispatcher, take `McpServer server` and
  `RequestContext<CallToolRequestParams> ctx` as tool parameters and call
  `server.NotifyProgressAsync(ctx.Params!.ProgressToken!.Value, value)`. That method is declared on the base class
  `McpSession` (signature verified, call not exercised).
- **Cancellation**: `notifications/cancelled {requestId}` cancels the tool's `CancellationToken` immediately, and **no
  response** is sent for that request. The behaviour is identical on 2025-06-18 and 2026-07-28. The COM call itself
  can't be aborted (DESIGN §3.2).
- **Concurrency**: requests are dispatched concurrently. Two 1.5 s blocking calls both finished at 1.52 s on different
  threads, and a third quick call was answered at once. This makes DESIGN §3.2's queue-bypassing `dialog_*` tools
  possible, and it means `BUSY` must be designed in: queue with a short bounded wait, then return `BUSY` with the
  current operation.
- **stdin EOF**: an idle server exits in 0.03 s. With a call in flight, the SDK **waits** for the call and does not
  cancel its token. An 8 s call delayed exit by 7.5 s. Requests the server hasn't started reading when EOF arrives are
  **dropped**: writing `initialize` + `tools/call` and closing stdin at once produced no response at all (3 of 3 runs),
  while waiting 0.5 s before closing produced both. A piped canned request file therefore returns nothing. Keep stdin
  open until the responses arrive, as `mcp_smoke.py` / `mcp_client.py` already does.
- **Claude Code** [D]:
  - Wall-clock limit per call: `MCP_TOOL_TIMEOUT` (default about 28 h) or a per-server `"timeout"` in `.mcp.json`.
    Progress does not extend it.
  - **Idle timeout of 30 min** for stdio when there is neither a response nor progress
    (`CLAUDE_CODE_MCP_TOOL_IDLE_TIMEOUT`). `sim_static` must report progress if it can run that long.
  - Main-conversation calls that run longer than 2 min move to a background task: Claude continues working, and
    `/tasks` shows the latest progress.
  - On Windows, at exit, Claude Code closes stdin and then kills the process tree 300 ms later. In-flight work is
    lost: the DESIGN §3.10 journal must restore preferences at the next start (or first connect).

---

## 7. Structured content and `outputSchema` [V], not advisable for v1

- `[McpServerTool(UseStructuredContent = true)]` adds `outputSchema`, generated from the return type, to `tools/list`.
  Each result then carries `structuredContent` **and** the same JSON again as a text block, so the payload doubles.
- For a non-object return such as `double[]` on revisions below 2026-07-28, the SDK wraps the schema as
  `{"type":"object","properties":{"result":…},"required":["result"]}` and the value as `{"result":[1,2,3]}`. On
  2026-07-28 both are natural (`{"type":"array",…}` and `[1,2,3]`), so the result shape depends on the negotiated
  revision.
- When a tool returns `CallToolResult`, `OutputSchemaType = typeof(Dto)` sets the schema, and you must set
  `StructuredContent = JsonSerializer.SerializeToElement(dto, McpJson.Options)` on every successful result yourself.
  The MCP spec requires conforming structured results whenever a schema is declared, and says clients SHOULD validate
  them. [D]
- The Claude Code docs describe text and image results only. Claude reads the text JSON, so structured output adds
  tokens and failure modes without a benefit. Keep `UseStructuredContent` off and return compact JSON text.

---

## 8. stdout, stderr and logging [V]

- Without `ClearProviders()`, `Host.CreateApplicationBuilder`'s console logger writes `info: Microsoft.Hosting.Lifetime…
  Application started…` and every SDK log line to **stdout**, in the middle of the JSON-RPC stream. The probe client
  tolerated it; a strict client may not. Fix it with §1 (empty builder, or `ClearProviders()`, plus
  `AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace)`).
- `Console.WriteLine` inside a tool emits a raw non-JSON line on stdout. `Console.SetOut(Console.Error)` at startup sends
  it to stderr, and the protocol keeps working (the transport doesn't use `Console.Out`). Interop libraries and the
  prototype's `--probe` output then also go to stderr.
- At `Information`, the SDK logs every request (`request handler called/completed`, `"x" completed. IsError = …`) and
  every tool exception at `Error` with a stack trace. `AddFilter("ModelContextProtocol", LogLevel.Warning)` removes the
  per-request noise.
- MCP client logging (`McpServer.AsClientLoggerProvider()`, `LoggingLevel`, `logging/setLevel`, `notifications/message`)
  is `[Obsolete]` MCP9005, because Logging is deprecated in 2026-07-28. Messages flow only after the client sets a
  level. Don't use it.
- **File logging:** `Microsoft.Extensions.Logging` has no file provider, so the current server uses a small custom
  `ILoggerProvider` (`Hosting/FileLogger.cs`). `SWMCP_LOG_LEVEL` (default `Information`) sets the file level; the file
  path is `<SWMCP_DATA_DIR>\logs\solidworks-mcp-<yyyyMMdd>.log` with a fixed filename, where `SWMCP_DATA_DIR` defaults
  to `%LOCALAPPDATA%\solidworks-mcp` and overrides it; files are kept 7 days. Console/stderr output stays at Warning
  and above. See [`USAGE.md#configuration`](USAGE.md#configuration) and DESIGN §3.14.

---

## 9. Catalog check [V]

`solidworks-mcp --check-catalog` (handled in `Program.cs`, §1) builds the host without starting the transport and runs
`CatalogCheck.Problems` (`src/SolidWorksMcp.Server/Hosting/CatalogCheck.cs`). Current checks:

- duplicate tool names;
- tool names are snake_case (`^[a-z][a-z0-9_]*$`) and at most 111 characters (so `mcp__solidworks__<name>` stays within
  Claude Code's 128-character limit);
- non-empty description of at most 4,096 characters; a `Title` is present;
- parameter names are camelCase ASCII (`^[a-z][A-Za-z0-9]{0,63}$`) and every parameter has a `[Description]`;
- all four annotation hints are explicitly set; a read-only tool is not also destructive; `OpenWorld` is false except
  for the VBA tool;
- each tool's serialized schema + description is at most 6 KB (`6144` bytes);
- the serialized `tools/list` averages at most 1,536 bytes per tool (`CatalogCheck.AverageToolBudget`);
- the server instructions are at most 4,096 characters.

It prints `CATALOG: <count> tools, tools/list <KB> KB` and either `CATALOG: ok` or the problem list to stderr, exiting 0
or 1. `solidworks-mcp --tools-md <path>` writes the generated Markdown tool reference from the same live catalog.

The same checks run as the xUnit contract test in `tests/SolidWorksMcp.LiveTests/ContractTests.cs`:
`Tool_catalog_follows_the_conventions` calls `CatalogCheck.Problems(out int count, out int bytes)` and asserts no
problems, at least 20 tools, and average bytes per tool within `CatalogCheck.AverageToolBudget`.
`EntityRef_schemas_are_compacted_and_documented_once` checks the `SchemaCompactor` result against `Instructions.Text`,
and `Server_instructions_fit_the_client_limit` checks the 500–4,096 char range. The catalog tests need no running
SOLIDWORKS.

Verified SDK detail: `host.Services.GetServices<McpServerTool>()` returns **every** registration, duplicates included,
with schemas as served (DI parameters already removed), whereas the served `ToolCollection` keeps only the first of
each name. `CatalogCheck` now inspects `ServerSetup.ListedTools(host.Services)` (the post-`SchemaCompactor`
`McpServerOptions.ToolCollection`).

---

## 10. Limits and naming rules

| Item | SDK 2.3.0 [V] | Claude API [D] | Claude Code [D] |
|---|---|---|---|
| Tool name | `^[A-Za-z0-9_.-]{1,128}\z`. An invalid name throws `ArgumentException` at host start, and the process dies before `initialize`. | `^[a-zA-Z0-9_-]{1,128}$`, so **no dots** | Full name `mcp__<server>__<tool>`; a tool whose full name is over 128 chars is omitted. Plugin servers use `mcp__plugin_<plugin>_<server>__<tool>`, with characters outside `[A-Za-z0-9_-]` replaced by `_`. |
| Name when `Name` is unset | snake_case of the method name (`GetModelInfo` → `get_model_info`) | | |
| Duplicate names | silently dropped; the first registration wins | | |
| Tool description | no limit (20,000 chars accepted) | | cut at 4,096 chars when loaded up front, or 16,384 through tool search (`CLAUDE_CODE_MAX_MCP_DESCRIPTION_LENGTH`) |
| Server instructions | no limit | | cut at 4,096 chars |
| Top-level parameter names | the C# identifier | | 1–64 chars of `[A-Za-z0-9_.-]`; otherwise the tool is excluded. The schema must be valid JSON Schema 2020-12. Root-level `anyOf`/`oneOf`/`allOf` is flattened (the SDK never emits it). |
| Tool count | the current 164-tool catalog (15 toolsets) fits in one `tools/list` page; no `nextCursor` | | tools are deferred behind tool search by default |
| Result size | none | | warning above 10k tokens; `MAX_MCP_OUTPUT_TOKENS` defaults to 25k; text over 50,000 chars moves to a file unless `_meta` raises the limit; images count toward the token limit; `isError` text over ~11k chars is middle-truncated |

---

## 11. Wire shapes for `tools/mcp_smoke.py` [V]

**Current state:** `tools/mcp_smoke.py` (through `tools/mcp_client.py`, whose default protocol is `2025-06-18`) tests
only the 2025-06-18 `initialize` handshake pass (its `tools/list`, tool-call, error and scenario checks all run in that
session). The 2026-07-28 `server/discover` pass is **not implemented yet** in the smoke script; it is recorded here as
a future gap. No script change accompanies this note.

2025-06-18, the form the current smoke script uses:

```json
{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"mcp_smoke","version":"0.1"}}}
{"jsonrpc":"2.0","method":"notifications/initialized"}
{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"sim_static","arguments":{},"_meta":{"progressToken":"p1"}}}
```

2026-07-28, which Claude Code's v2 runtime uses. When this is added as a second smoke pass, send the same three `_meta`
keys on every request. A request without `io.modelcontextprotocol/protocolVersion` is rejected with `-32602` ("Requests
using protocol version '2026-07-28' must include '_meta/io.modelcontextprotocol/protocolVersion'").

```json
{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"mcp_smoke","version":"0.1"},"io.modelcontextprotocol/clientCapabilities":{}}}}
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"mcp_smoke","version":"0.1"},"io.modelcontextprotocol/clientCapabilities":{}}}}
```

Other message shapes:

- Progress: `{"method":"notifications/progress","params":{"progressToken":"p1","progress":1,"total":3,"message":"mesh"}}`
  arrives before the response.
- Cancel: send `{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":5,"reason":"stop"}}`; no
  response follows for id 5.
- Errors: tool failures arrive as `result.isError: true` with the code as the first token of `content[0].text`. An
  unknown tool is a top-level `error` (`-32602`), so the script must accept both shapes.
