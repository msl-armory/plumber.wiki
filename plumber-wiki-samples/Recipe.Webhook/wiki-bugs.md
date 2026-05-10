# Wiki bugs — Recipe-Webhook-Receiver.md

Issues found while building the recipe under strict (`TreatWarningsAsErrors=true`,
`AnalysisMode=All`) settings.

## 1. `JsonOptions.Default` is referenced but never defined

**Severity:** blocking — recipe will not compile as written.

`ParsePayloadMiddleware.InvokeAsync` calls:

```csharp
var payload = JsonSerializer.Deserialize<WebhookPayload>(
    context.Request.Body.Span,
    JsonOptions.Default);
```

There is no `JsonOptions` class anywhere on the page. ASP.NET Core's
`Microsoft.AspNetCore.Http.Json.JsonOptions` exists but it does not expose a
static `Default` property and it isn't a `JsonSerializerOptions` (it wraps one).
A reader copy-pasting the snippet gets a `CS0103: The name 'JsonOptions' does
not exist in the current context`.

**Fix in this sample:** added a small `JsonOptions` static holder that exposes
a `JsonSerializerOptions(JsonSerializerDefaults.Web)` instance — the web
defaults give camelCase property name handling so the wiki's lowercase JSON
(`{"orderId":"…"}`) maps onto the PascalCase record properties.

## 2. `WebhookPayload` polymorphic deserialization will throw at runtime

**Severity:** blocking — code compiles, runtime is broken.

`WebhookPayload` is declared `abstract` and the wiki tells you to call:

```csharp
JsonSerializer.Deserialize<WebhookPayload>(...)
```

`System.Text.Json` cannot construct an abstract type without polymorphism
configured. Out of the box this throws
`NotSupportedException: Deserialization of types without a parameterless
constructor, a singular parameterized constructor, or a parameterized
constructor annotated with 'JsonConstructorAttribute' is not supported.`

The wiki's payload includes a `"type":"order.created"` discriminator field, so
the *intent* is clearly type-tagged polymorphism — but no `[JsonPolymorphic]` /
`[JsonDerivedType]` attributes are present, and there's no custom converter.

**Fix in this sample:** added `[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]`
and `[JsonDerivedType(...)]` annotations to `WebhookPayload`. Also note the
discriminator collides with the recipe's positional record parameter named
`Type`; the JSON discriminator and the property-bag both want the key `type`.
With STJ's web defaults that works (the discriminator is consumed before
property binding) but it's a footgun the wiki should call out.

## 3. `WebhookSecrets` is referenced but never defined, and the wired-up `Configure<T>` won't bind it

**Severity:** blocking — recipe will not compile *and* the configuration shape
the test fixture uses won't bind even after you supply a class.

The middleware injects `IOptionsMonitor<WebhookSecrets>` and calls
`secrets.CurrentValue.GetSecret(provider)`. Neither `WebhookSecrets` nor a
`GetSecret` extension/method exists anywhere on the page.

The endpoint registration does:

```csharp
builder.Services.Configure<WebhookSecrets>(
    builder.Configuration.GetSection("Webhooks"));
```

…and the test fixture seeds:

```csharp
new("Webhooks:stripe", "test-secret")
```

Even after you write a `WebhookSecrets` class, the configuration binder cannot
project a flat `Webhooks:<provider> = <secret>` shape onto a strongly-typed
property without a wrapping section (`Webhooks:Providers:stripe = …`).

**Fix in this sample:** added a minimal `WebhookSecrets` with a
`Dictionary<string,string> Providers` property and a `GetSecret(provider)`
method. Wired it up in `Program.cs` with a hand-rolled `Configure` action that
walks `Webhooks:*` children directly so the wiki's exact configuration shape
keeps working. Worth flagging in the recipe text.

## 4. `IOrderService` and `OrderService` are referenced but never defined

**Severity:** blocking — recipe will not compile as written.

`DispatchMiddleware.InvokeAsync` declares `IOrderService orders` as a
method-injected parameter and the endpoint wiring does
`builder.Services.AddScoped<IOrderService, OrderService>()`. Neither type is
defined on the page.

This is harder to wave off as "obviously you'll bring your own service" because
the recipe makes a pedagogical point of using *method injection* for a *scoped*
service, and the missing type is the load-bearing example for that point.

**Fix in this sample:** added an `IOrderService` interface with the two
`HandleCreatedAsync` / `HandleRefundedAsync` methods the dispatcher calls, plus
a no-op `OrderService` that just logs.

## 5. `Convert.FromHexString(sent)` is unguarded against malformed input

**Severity:** logic bug — will leak `FormatException` to the caller.

The signature middleware unconditionally calls
`Convert.FromHexString(sent)` on whatever the client sent in the
`X-Signature` header. Any non-hex value (odd length, non-hex characters)
throws `FormatException`, which is *not* caught and will bubble up as an HTTP
500. A hostile sender can therefore force the endpoint to alarm on
unhandled exceptions.

The behaviour the recipe wants — "treat any signature mismatch as 401" —
should explicitly include "any malformed signature header" too.

**Fix in this sample:** wrapped the `FromHexString` call in a try/catch and
return `WebhookResponse.Unauthorized` on `FormatException`. Worth fixing in
the recipe text since signature verification is a security boundary.

## 6. Wiki test code drifts from the production code it tests

**Severity:** blocking — wiki test will not compile against wiki sample.

The test fixture sends a body of:

```json
{"type":"order.created","orderId":"ord-1","total":42.0}
```

…which is camelCase JSON. The `OrderCreatedPayload` record on the same page
declares `OrderId` and `Total` (PascalCase). Without
`PropertyNameCaseInsensitive = true` (or the web defaults) STJ will not bind
those, so even a passing signature would produce a payload with default
`OrderId`/`Total`.

This sample's `JsonOptions.Default` uses `JsonSerializerDefaults.Web`, which
sets `PropertyNameCaseInsensitive = true` and avoids the issue. Worth
making explicit in the wiki.

## 7. `Body.Span` over `ReadOnlyMemory<byte>` is a quiet capture trap

**Severity:** style note, not a bug for this recipe.

`WebhookRequest` holds the body as `ReadOnlyMemory<byte>`. The signature
middleware uses `context.Request.Body.Span` and the parse middleware does the
same. This is fine because the pipeline is single-threaded per request and the
body is materialized before the middleware runs. But: a reader who copies the
shape into a fan-out pipeline (e.g. to verify the signature in parallel with
parsing) cannot store a `Span` in a field. Worth a sentence in the recipe to
pre-empt the question.

## 8. Build-strictness adjustments (applies to all sample recipes, not specific to webhook)

These aren't wiki bugs — they're stricter-build adjustments needed when the
sample inherits Plumber's gold-standard project settings. Worth noting in
wiki text or as a "tested under strict build" footnote so readers don't bounce
off:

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
- Plumber 3.x via `ProjectReference` to `D:\plumber\Plumber\Plumber.csproj`
- ASP.NET Core 10 (`Microsoft.NET.Sdk.Web`)
