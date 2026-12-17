# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.6.2] - 2026-12-16

### Security

- **The legacy envelope no longer echoes the exception message for unmapped (500) errors.** For an exception that does not match any of `ValidationException`, `NotFoundException`, `UnauthorizedException`, `ForbiddenException`, `ConflictException`, `TooManyRequestsException` or `ProblemException`, the legacy `{error, details}` envelope put `ex.Message` in `details`, while the `application/problem+json` document for the same exception already used a fixed, generic `detail` (GS-04). `details` now carries that same fixed text ("An unexpected error occurred. If it persists, contact support quoting the traceId."), and the original message is still written to the function log, unchanged. None of the mapped exception types above change. This anticipates, ahead of 3.0, the "legacy envelope keeps its historical `details: ex.Message` until 3.0" note from 2.4.0. A consumer that read `details` on an unmapped 500 to recover the original message must now throw a mapped exception (e.g. `ConflictException`, `NotFoundException`) or a `ProblemException` carrying that message instead of an untyped exception. Found during the SWP-154 security review of native-passkey-backend; no known exploit trigger, informational severity.

## [2.6.1] - 2026-12-10

### Security

- **The access line no longer logs the requested path.** `FunctionHandler` logged `"{Function}: {METHOD} {path}"` for every request, with the raw path. Path parameters can hold personal data or bearer-like tokens (an unsubscribe token that embeds the recipient address, an e-mail address in `/suppressions/{email}`), so anyone with read access to the logs could collect them. The line now carries the matched route template instead (`GET /v1/unsubscribe/{token}`); a request that matches no route logs `GET (no matching route)` and the health check logs `GET (health check)`. Found in native-mail-backend ([swepay/native-mail-backend#75](https://github.com/swepay/native-mail-backend/issues/75)).

### Non-Breaking

- No public API change. Only the text of the access log line changes; a log query that filtered on a concrete path must filter on the route template.

## [2.6.0] - 2026-11-25

### Added

- **`RoutedApiGatewayFunction.SelectErrorResponseFormat(ErrorResponseFormatContext)`** (protected virtual) — closes [swepay/native-guard-backend#153](https://github.com/swepay/native-guard-backend/issues/153). `ErrorResponseFormat` (2.4.0+) picks the error format for the whole function; there was no way to vary it per route or per request. This adds a second override point, called once for every error the router produces (route-not-found, 401/403 from authorization, every mapped exception including the 500 fallback), that receives an `ErrorResponseFormatContext` (`Method`, `Path`, and the matched `Route`, which is `null` exactly for route-not-found) and returns the `ErrorResponseFormat` to use for that one error. The default implementation returns the existing `ErrorResponseFormat` property unchanged.
- New type `ErrorResponseFormatContext` (`Method`, `Path`, `Route`).

### Non-Breaking

- A function that only overrides `ErrorResponseFormat` (2.4.0+) and never overrides `SelectErrorResponseFormat` is byte-for-byte unchanged: the new method's default body is `=> ErrorResponseFormat;`. The four internal call sites (`CreateRouteNotFoundResponse`, the authorization 401/403 branch, and the exception-mapping branch, both inside `FunctionHandler`) now resolve the format through `SelectErrorResponseFormat` instead of reading the property directly, but produce the identical decision when the method is not overridden.
- See [ADR-0002](adr/0002-per-request-error-response-format-selection.md) for the alternative considered and discarded (a per-route `.WithErrorFormat(...)` builder call) and why it does not cover the route-not-found case by itself.

## [2.5.1] - 2026-11-24

### Changed

- Same code as 2.5.0, republished as 2.5.1. The 2.5.0 tag never reached nuget.org because the CI API key had expired. The `publish` job now uses NuGet Trusted Publishing (OIDC) instead of a long-lived API key.

## [2.5.0] - 2026-11-24

### Added

- **`IRouteEndpointBuilder.Accepts<TBody>()`** — closes [swepay/native-guard-backend#97](https://github.com/swepay/native-guard-backend/issues/97) (Option A). Declares that the real request body type for a `MapPost`/`MapPut`/`MapPatch` route is `TBody`, separate from the route's command type. Several routes bind their command from a mix of path parameters, headers, and claims, with only a subset of properties coming from the JSON body (e.g. `EnsureExternalIdpUserCommand` carries `realmId`/`assertionToken`/`callerClientId`/`callerIpAddress`, all server-derived, alongside the few fields the body DTO actually has). Before this release there was no way to tell an OpenAPI generator reading the route that the body is narrower than the command; `.Accepts<TBody>()` closes that gap by recording `RouteDefinition.RequestBodyType`.
- `RouteDefinition.RequestBodyType` (`Type?`, settable, defaults to `null`) — the resolved body type, or `null` when the command type is also the body type (historical default, unchanged).

### Non-Breaking

- Routes that never call `.Accepts<TBody>()` keep `RequestBodyType == null` and behave exactly as before. `NativeLambdaRouter` does not deserialize the body itself in either case — this is metadata for doc generators (`NativeLambdaRouter.SourceGenerator.OpenApi` 1.9.0+ reads it to emit `requestBody` from `TBody` instead of the command).

## [2.4.0] - 2026-10-30

### Added

- **RFC 9457 `application/problem+json` error responses (opt-in)** — closes [#32](https://github.com/swepay/native-lambda-router/issues/32). Override `ErrorResponseFormat` to return `ErrorResponseFormat.ProblemDetails` and every error the router produces (mapped exceptions, 401/403 from authorization, route-not-found) becomes a problem document with `type` under `https://errors.swepay.com.br/`, `title`, `status`, `detail`, `instance` (request path) and the Swepay extensions `traceId` and `errors[]`. Consumers no longer need to reimplement the conversion at the edge (GS-04).
- New types: `ProblemDetails`, `ProblemFieldError`, `ProblemTypes` (shared `common/*` catalog slugs + `ToUri`), `ErrorResponseFormat`.
- New `ProblemException` base class: domain exceptions declare their own `status`, catalog `type` slug, `title`, optional `errors[]` and `retryAfter`; the router maps them in both formats (legacy envelope uses the title as `error`).
- `ValidationException(string message, IReadOnlyList<ProblemFieldError> errors)` to carry field-level failures into `errors[]`.
- `SerializeProblemDetails` (virtual) — the router serializes problem documents itself with `RouterJsonContext` (source-gen, AOT-safe); consumers do not need to touch `SerializeResponse`. Override only to add extension members.
- `ResolveTraceId` (virtual) — `x-correlation-id` → `x-request-id` → X-Ray root from `x-amzn-trace-id` → API Gateway request id → Lambda request id.
- `RouterJsonContext` now also covers `ProblemDetails` and `ProblemFieldError`.

### Changed (Non-Breaking)

- The exception-to-status mapping is now computed once (`MappedError`) and rendered per format; log messages and the legacy envelope are unchanged.
- In problem mode the response `Content-Type` is always `application/problem+json`, overriding the route's `Produces()`; other route headers are kept.
- In problem mode an unexpected exception (500) never echoes `ex.Message` in `detail` (LGPD). The legacy envelope keeps its historical `details: ex.Message` until 3.0.

### Build

- `Microsoft.SourceLink.GitHub` 10.0.202 → 10.0.403: the transitive `Microsoft.Build.Tasks.Git` 10.0.202 carries CVE-2026-62900 (GHSA-23fw-v26w-5fgq) and NuGet audit (NU1902, warnings-as-errors) was failing `dotnet restore` in CI. Build-time only; no runtime impact.

### Deprecation Notice

- `ErrorResponseFormat.LegacyEnvelope` remains the default throughout 2.x. **3.0 will flip the default to `ProblemDetails`**; consumers that need the old envelope after that must override `ErrorResponseFormat` explicitly.

## [2.3.0] - 2026-08-12

### Fixed

- **Path parameter name casing was silently lowercased, breaking declared-casing lookups**: `RouteBuilder` normalized the *entire* route template — including `{paramName}` tokens — to lowercase at registration time. `RouteMatcher` compiles named capture groups straight from that template, so a route declared as `/tenants/{tenantId}/dimension` produced a group (and therefore a `RouteContext.PathParameters` key) named `tenantid`, not `tenantId`. Consumers doing `PathParameters.TryGetValue("tenantId", ...)` — the natural thing to do, matching what they declared — always got `false`. This broke `POST /v1/marketplace/tenants/{tenantId}/dimension` in `swepay-marketplace-subscription-hub` in production (endpoint returned 400).
- Root cause was twofold, both fixed:
  1. `RouteBuilder`'s path normalization now lowercases only the *static* segments of the template; the casing declared inside `{paramName}` tokens is preserved verbatim. Path matching itself is unaffected — it was, and remains, case-insensitive via `RegexOptions.IgnoreCase`.
  2. `RouteMatcher.Match`'s `PathParameters` dictionary (and `RouteContext.PathParameters`'s default) now use `StringComparer.OrdinalIgnoreCase`, so lookups succeed regardless of the casing the caller uses — defense in depth on top of fix (1).

### Changed (Observable, Non-Breaking)

- `RouteContext.PathParameters` keys now match the casing declared in the route template (e.g. `{tenantId}` -> key `"tenantId"`, previously always lowercase). Existing code that already looked up parameters by their lowercased name (e.g. `PathParameters["tenantid"]`) keeps working, because lookups are now case-insensitive.
- Public types are unchanged (`PathParameters` is still `Dictionary<string, string>`); this is a MINOR bump because the change is purely additive/corrective in behavior — no signature changed, and no previously-working call site is broken. Code that (incorrectly) relied on the lowercased key as an implementation detail continues to work due to the case-insensitive comparer.

## [2.2.0] - 2026-04-22

### Added

- **HTTP 429 Too Many Requests support** via new `TooManyRequestsException`. When thrown from an `ExecuteCommandAsync` handler (or any downstream code), the router maps it to a `429` status code with an `ErrorResponse` body. This closes the last gap in the standard REST error palette the router exposes (was previously 400/401/403/404/409/500).
- **`Retry-After` response header**: `TooManyRequestsException` accepts an optional `TimeSpan retryAfter` parameter. When present, the router emits `Retry-After: <seconds>` using delta-seconds per RFC 7231 §7.1.3, rounded up (minimum 1s so sub-second hints still signal "wait a bit" rather than "retry immediately"). When absent, no `Retry-After` header is emitted — callers relying on default client back-off are unaffected.

### No Breaking Changes

- Pure additive release: new exception class, new catch branch before the generic `Exception` handler. All existing exception-to-status mappings unchanged. `RoutedApiGatewayFunction`'s abstract surface unchanged.

## [2.1.0] - 2026-02-20

### Added

- **Lambda Authorizer support (REQUEST type, payload format 2.0)**: `BuildRouteContext` now reads claims from `Authorizer.Lambda` (`Dictionary<string, object>`) when `Authorizer.Jwt.Claims` is null or empty. This enables support for API Gateway Lambda Authorizers with `EnableSimpleResponses: true`, which is required for multi-realm Identity Providers where the JWT issuer varies per realm.
- Priority order: JWT Authorizer claims are preferred when both are present.
- Lambda context values (`object`) are converted to `string` via `.ToString()` — safe for simple response format (strings, numbers, booleans).
- Null values in the Lambda context are skipped.
- All existing authorization features (`RequireRole`, `RequireClaim`, `RequireAssertion`, policies) work transparently with both authorizer types.

### No Breaking Changes

- `RouteContext.Claims` remains `Dictionary<string, string>`.
- All existing JWT Authorizer behavior is unchanged.
- No new public API surface — the fallback is automatic and internal.

## [2.0.3] - 2026-02-17

### Fixed

- **Path parameter case preservation**: Path parameter values now preserve their original casing from the request URL. Previously, values were lowercased during path normalization (e.g., `/realms/Master` would yield `realmId = "master"` instead of `"Master"`).
- **Health check path matching**: `IsHealthCheckPath` now uses case-insensitive comparison instead of relying on pre-lowercased input.

### Changed

- Replaced FluentAssertions with Shouldly in all test files.

## [2.0.0] - 2026-01-24

### ⚠️ Breaking Changes

This is a major release with several breaking changes to improve Native AOT compatibility and add authorization support.

#### Constructor Changes

**Before (v1.x):**
```csharp
public Function(IMediator mediator)
    : base(mediator, JsonSerializerContext.Default.Options)
{
}
```

**After (v2.0.0):**
```csharp
// Option 1: Singleton mediator
public Function(IMediator mediator)
    : base(mediator)
{
}

// Option 2: Scoped mediator (new)
public Function(IServiceProvider serviceProvider)
    : base(serviceProvider)
{
}
```

The `JsonSerializerOptions` parameter has been removed from the constructor. JSON serialization is now handled entirely through the abstract `SerializeResponse` method.

#### SerializeResponse is now Abstract

**Before (v1.x):**
```csharp
// Optional override with reflection-based fallback
protected override string SerializeResponse(object response)
{
    return response switch
    {
        MyResponse r => JsonSerializer.Serialize(r, MyContext.Default.MyResponse),
        _ => JsonSerializer.Serialize(response) // Reflection fallback (not AOT-safe)
    };
}
```

**After (v2.0.0):**
```csharp
// Required implementation - no reflection fallback
protected override string SerializeResponse(object response)
{
    return response switch
    {
        MyResponse r => JsonSerializer.Serialize(r, AppJsonContext.Default.MyResponse),
        // Router internal types (required)
        ErrorResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.ErrorResponse),
        HealthCheckResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.HealthCheckResponse),
        RouteNotFoundResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.RouteNotFoundResponse),
        _ => throw new NotSupportedException($"No serializer for {response.GetType().Name}")
    };
}
```

#### ExecuteCommandAsync Signature Changed

**Before (v1.x):**
```csharp
protected override async Task<object> ExecuteCommandAsync(
    RouteMatch match, 
    RouteContext context)
{
    var command = match.Route.CommandFactory(context);
    return command switch
    {
        GetItemsCommand cmd => await Mediator.Send(cmd),
        // ...
    };
}
```

**After (v2.0.0):**
```csharp
protected override async Task<object> ExecuteCommandAsync(
    RouteMatch match, 
    RouteContext context,
    IMediator mediator)  // <-- New parameter
{
    var command = match.Route.CommandFactory(context);
    return command switch
    {
        GetItemsCommand cmd => await mediator.Send(cmd),  // Use parameter
        // ...
    };
}
```

The mediator is now passed as a parameter to ensure proper scoping when using `IServiceProvider` constructor.

#### Route Methods Return IRouteEndpointBuilder

**Before (v1.x):**
```csharp
// Returned IRouteBuilder for chaining multiple routes
routes.MapGet<Cmd1, Res1>("/path1", ctx => new Cmd1())
      .MapPost<Cmd2, Res2>("/path2", ctx => new Cmd2());
```

**After (v2.0.0):**
```csharp
// Returns IRouteEndpointBuilder for authorization configuration
routes.MapGet<Cmd1, Res1>("/path1", ctx => new Cmd1())
      .RequireAuthorization("policy");

routes.MapPost<Cmd2, Res2>("/path2", ctx => new Cmd2())
      .RequireRole("admin");
```

#### RequiresAuth Property Deprecated

The `RouteDefinition.RequiresAuth` property is deprecated. Use `AuthorizationOptions` instead:

```csharp
// Deprecated
route.RequiresAuth = true;

// Use instead
routes.MapGet<Cmd, Res>("/path", ctx => new Cmd())
      .RequireAuthorization();
```

---

### Added

#### Fluent Authorization API

New fluent authorization system inspired by ASP.NET Core Minimal APIs:

```csharp
// Define policies
protected override void ConfigureAuthorization(AuthorizationBuilder auth)
{
    auth.AddPolicy("admin_api", policy => policy
        .RequireRole("admin")
        .RequireClaim("scope", "api:read", "api:write"));
    
    auth.AddPolicy("premium_users", policy => policy
        .RequireClaim("subscription", "premium", "enterprise")
        .RequireAssertion(ctx => ctx.Headers.ContainsKey("X-Api-Key")));
}

// Apply to routes
protected override void ConfigureRoutes(IRouteBuilder routes)
{
    routes.MapGet<GetItemsCommand, GetItemsResponse>("/items", ctx => new GetItemsCommand())
          .RequireAuthorization("admin_api");
    
    routes.MapDelete<DeleteCommand, DeleteResponse>("/items/{id}", ctx => new DeleteCommand(ctx.PathParameters["id"]))
          .RequireRole("admin", "moderator");
    
    routes.MapGet<PublicDataCommand, PublicDataResponse>("/public", ctx => new PublicDataCommand())
          .AllowAnonymous();
}
```

**New Authorization Methods:**

| Method | Description |
|--------|-------------|
| `.RequireAuthorization(policies...)` | Requires authentication and optionally specific policies |
| `.RequireRole(roles...)` | Requires at least one of the specified roles |
| `.RequireClaim(type, values...)` | Requires a claim with specific values |
| `.AllowAnonymous()` | Bypasses all authorization |

**Policy Builder Methods:**

| Method | Description |
|--------|-------------|
| `.RequireRole(roles...)` | User must have at least one role |
| `.RequireClaim(type)` | User must have this claim (any value) |
| `.RequireClaim(type, values...)` | User must have claim with specific value |
| `.RequireAssertion(func)` | Custom authorization logic |

**Supported Role Claim Types:**
- `role`, `roles`
- `cognito:groups` (AWS Cognito)
- `groups`

#### Scoped Mediator Support

New constructor for scoped dependency injection:

```csharp
public class Function : RoutedApiGatewayFunction
{
    public Function(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
}
```

Helper methods:
- `UsesScopedMediator` - Check if using scoped resolution
- `CreateScopedMediator()` - Create scope and get mediator

#### AOT-Compatible Response Types

New strongly-typed response classes with source-generated JSON context:

| Type | Description |
|------|-------------|
| `ErrorResponse` | Standard error (400, 401, 403, 404, 409, 500) |
| `HealthCheckResponse` | Health check endpoint |
| `RouteNotFoundResponse` | Route not found (404) |
| `RouterJsonContext` | Pre-configured JSON serialization |

```csharp
// Use RouterJsonContext for internal types
JsonSerializer.Serialize(error, RouterJsonContext.Default.ErrorResponse);
JsonSerializer.Serialize(health, RouterJsonContext.Default.HealthCheckResponse);
JsonSerializer.Serialize(notFound, RouterJsonContext.Default.RouteNotFoundResponse);
```

#### New Classes

- `AuthorizationPolicy` - Represents a named authorization policy
- `AuthorizationPolicyBuilder` - Fluent builder for policies
- `AuthorizationBuilder` - Configures policies for the function
- `AuthorizationService` - Validates authorization requirements
- `AuthorizationResult` - Result of authorization check
- `RouteAuthorizationOptions` - Per-route authorization settings
- `IRouteEndpointBuilder` - Fluent endpoint configuration
- `RouteEndpointBuilder` - Implementation

---

### Changed

- `GetHealthCheckResponse()` now returns `HealthCheckResponse` instead of `object`
- All anonymous type responses replaced with concrete types
- Removed `System.Text.Json` import from base class (no longer uses reflection)
- Added `Microsoft.Extensions.DependencyInjection.Abstractions` dependency

---

### Removed

- `JsonSerializerOptions` constructor parameter
- Default implementation of `SerializeResponse` (now abstract)
- Reflection-based JSON serialization fallback

---

### Fixed

- **IL2026**: No longer uses `JsonSerializer.Serialize(Object, Type, JsonSerializerOptions)`
- **IL3050**: No longer requires runtime code generation for JSON

---

## Migration Guide

### Step 1: Update Constructor

```csharp
// Before
public Function(IMediator mediator)
    : base(mediator, JsonSerializerContext.Default.Options)
{ }

// After
public Function(IMediator mediator)
    : base(mediator)
{ }
```

### Step 2: Implement SerializeResponse

```csharp
protected override string SerializeResponse(object response)
{
    return response switch
    {
        // Your types
        GetItemsResponse r => JsonSerializer.Serialize(r, AppJsonContext.Default.GetItemsResponse),
        CreateItemResponse r => JsonSerializer.Serialize(r, AppJsonContext.Default.CreateItemResponse),
        
        // Router types (always include)
        ErrorResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.ErrorResponse),
        HealthCheckResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.HealthCheckResponse),
        RouteNotFoundResponse r => JsonSerializer.Serialize(r, RouterJsonContext.Default.RouteNotFoundResponse),
        
        _ => throw new NotSupportedException($"No serializer for {response.GetType().Name}")
    };
}
```

### Step 3: Update ExecuteCommandAsync

```csharp
// Before
protected override async Task<object> ExecuteCommandAsync(
    RouteMatch match, RouteContext context)
{
    return command switch
    {
        GetItemsCommand cmd => await Mediator.Send(cmd),
        // ...
    };
}

// After
protected override async Task<object> ExecuteCommandAsync(
    RouteMatch match, RouteContext context, IMediator mediator)
{
    return command switch
    {
        GetItemsCommand cmd => await mediator.Send(cmd),  // Use parameter
        // ...
    };
}
```

### Step 4: Update Route Chaining (if applicable)

```csharp
// Before (chained routes)
routes.MapGet<C1, R1>("/a", ctx => new C1())
      .MapGet<C2, R2>("/b", ctx => new C2());

// After (separate statements)
routes.MapGet<C1, R1>("/a", ctx => new C1());
routes.MapGet<C2, R2>("/b", ctx => new C2());

// Or with authorization
routes.MapGet<C1, R1>("/a", ctx => new C1()).RequireAuthorization();
routes.MapGet<C2, R2>("/b", ctx => new C2()).AllowAnonymous();
```

### Step 5: Add Authorization (Optional)

```csharp
protected override void ConfigureAuthorization(AuthorizationBuilder auth)
{
    auth.AddPolicy("admin", policy => policy.RequireRole("admin"));
}

protected override void ConfigureRoutes(IRouteBuilder routes)
{
    routes.MapDelete<DeleteCmd, DeleteRes>("/items/{id}", ctx => new DeleteCmd(ctx.PathParameters["id"]))
          .RequireAuthorization("admin");
}
```

---

## [1.0.3] - 2026-01-20

### Fixed
- Minor bug fixes

## [1.0.2] - 2026-01-15

### Changed
- Documentation improvements

## [1.0.1] - 2026-01-10

### Fixed
- Package metadata updates

## [1.0.0] - 2026-01-05

### Added
- Initial release
- Declarative route mapping
- Path parameter extraction
- Health check endpoints
- Error handling with exceptions
- JWT claims access
- NativeMediator integration
