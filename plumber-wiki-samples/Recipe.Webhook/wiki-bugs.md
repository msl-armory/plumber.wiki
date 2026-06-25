# Wiki bugs — Recipe-Webhook-Receiver.md

Issues found while building the recipe under strict (`TreatWarningsAsErrors=true`,
`AnalysisMode=All`) settings.

## 1. `JsonOptions.Default` is referenced but never defined

**Fixed in the wiki (2026-06-25):** added a `JsonOptions` static holder exposing a `JsonSerializerOptions(JsonSerializerDefaults.Web)` instance.

## 2. `WebhookPayload` polymorphic deserialization will throw at runtime

**Fixed in the wiki (2026-06-25):** added `[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]` and `[JsonDerivedType(...)]` annotations so the abstract base deserializes via its `"type"` discriminator.

## 3. `WebhookSecrets` is referenced but never defined, and the wired-up `Configure<T>` won't bind it

**Fixed in the wiki (2026-06-25):** defined `WebhookSecrets` (with a `Providers` map and a `GetSecret(provider)` method) and replaced the broken `Configure<WebhookSecrets>(GetSection(...))` with a hand-rolled `Configure` action that walks the flat `Webhooks:<provider>` children so the configuration shape binds.

## 4. `IOrderService` and `OrderService` are referenced but never defined

**Fixed in the wiki (2026-06-25):** added an `IOrderService` interface (the two `HandleCreatedAsync`/`HandleRefundedAsync` methods the dispatcher calls) and a minimal logging `OrderService` implementation.

## 5. `Convert.FromHexString(sent)` is unguarded against malformed input

**Fixed in the wiki (2026-06-25):** wrapped the `Convert.FromHexString` call on the attacker-controlled `X-Signature` header in a try/catch that returns `WebhookResponse.Unauthorized` on `FormatException`, so malformed signatures are an auth failure instead of an HTTP 500.

## 6. Wiki test code drifts from the production code it tests

**Fixed in the wiki (2026-06-25):** made explicit that `JsonOptions.Default` uses `JsonSerializerDefaults.Web` (`PropertyNameCaseInsensitive = true`), so the camelCase test JSON binds onto the PascalCase records.

## 7. `Body.Span` over `ReadOnlyMemory<byte>`

**Severity:** style note, not a bug for this recipe. Sample-only.

`WebhookRequest` holds the body as `ReadOnlyMemory<byte>`, and both the
signature and parse middleware read `context.Request.Body.Span`. This is fine
because the pipeline is single-threaded per request and the body is
materialized before the middleware runs. A reader who copies the shape into a
fan-out pipeline (verifying the signature in parallel with parsing) cannot store
a `Span` in a field.

## 8. Build-strictness adjustments (applies to all sample recipes, not specific to webhook)

These aren't wiki bugs — they're stricter-build adjustments needed when the
sample inherits Plumber's project settings. Sample-only; not applied to the
wiki text:

- `CA1515` (types should be internal in apps) fires on every `public` record /
  class declared in the wiki snippets — `WebhookRequest`, `WebhookResponse`,
  `WebhookPayload`/`OrderCreatedPayload`/`OrderRefundedPayload`,
  `WebhookSecrets`, `IOrderService`, and the implicit `Program` partial. We
  flipped them all to `internal` (and `Program` to `internal partial class`,
  which still satisfies `WebApplicationFactory<Program>`).
- `CA1031` flags the outer `catch (Exception)` boundary in the endpoint. The
  wiki *recommends* this catch. Suppressed at the call site with a
  `#pragma warning disable CA1031` and an explanatory comment.
- `CA1812` is the standing project-wide suppression for middleware classes
  reflectively activated by Plumber.
- `CA2007` and `CA1308` are the same standing suppressions Plumber itself
  applies.
- `Recipe.Webhook.csproj` does **not** need
  `Microsoft.Extensions.Options.ConfigurationExtensions` as an explicit
  package reference — `Microsoft.NET.Sdk.Web` already pulls it in transitively
  and `NU1510` will fail the build if you add it. Worth a one-liner in the
  recipe ("the Web SDK already gives you Options + Configuration; don't
  re-reference them").
- `dotnet format` will rewrite imports and any LF line endings to CRLF. Run
  `dotnet format Recipe.Webhook.sln` after first build. Bare
  `dotnet format` throws `FileNotFoundException` because both the .sln and
  .csproj live in the same folder — always pass the .sln explicitly.

## Tested against

- .NET 10
- Plumber 5.1.0 via `ProjectReference` to `D:\plumber\Plumber\Plumber.csproj`
- ASP.NET Core 10 (`Microsoft.NET.Sdk.Web`)
