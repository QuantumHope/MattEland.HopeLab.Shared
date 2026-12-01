using System.Text.Json.Serialization;

namespace MattEland.HopeLab.SignIn;

internal sealed record TokenResponse(
    [property: JsonPropertyName("id_token")] string? IdToken,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken,
    [property: JsonPropertyName("error")] string? Error);

/// <summary>The Google "Desktop app" client a server names for its desktop apps. Google treats its secret as public.</summary>
public sealed record DesktopClient(string ClientId, string? ClientSecret);

internal sealed record IdTokenBody(string IdToken);

/// <summary>
/// A cookie as the secret store keeps it between runs. <see cref="HostOnly"/> is whether it was set without a
/// Domain attribute, so it goes back to this host alone; copies kept before it was recorded have none.
/// </summary>
internal sealed record StoredCookie(string Name, string Value, string Path, string Domain, bool Secure, bool HttpOnly, DateTime? ExpiresUtc,
    bool? HostOnly = null);

[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(DesktopClient))]
[JsonSerializable(typeof(IdTokenBody))]
[JsonSerializable(typeof(List<StoredCookie>))]
[JsonSerializable(typeof(System.Text.Json.JsonElement))]
internal sealed partial class SignInJson : JsonSerializerContext;
