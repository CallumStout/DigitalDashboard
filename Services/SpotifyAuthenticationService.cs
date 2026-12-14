using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using SpotifyAPI.Web;

public class SpotifyAuthenticationService
{
    internal static readonly string[] RequiredScopes =
    [
        Scopes.UserReadPlaybackState, Scopes.UserModifyPlaybackState,
        Scopes.UserReadCurrentlyPlaying, Scopes.UserLibraryRead,
        Scopes.PlaylistReadPrivate, Scopes.PlaylistReadCollaborative,
        Scopes.UserReadRecentlyPlayed, Scopes.UserTopRead
    ];

    private readonly string _clientId;
    private readonly string _tokenPath;

    public SpotifyAuthenticationService(string clientId)
    {
        _clientId = clientId;

        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DigitalDashboard");

        Directory.CreateDirectory(directory);

        _tokenPath = Path.Combine(directory, "spotify-token.json");
    }

    public async Task<PKCETokenResponse> AuthenticateAsync()
    {
        if (File.Exists(_tokenPath))
        {
            string json = await File.ReadAllTextAsync(_tokenPath);

            var savedToken = JsonSerializer.Deserialize<PKCETokenResponse>(json);

            if (savedToken != null && !string.IsNullOrWhiteSpace(savedToken.RefreshToken)
                && RequiredScopes.All(scope => (savedToken.Scope ?? "").Split(' ').Contains(scope)))
            {
                return savedToken;
            }
        }

        var redirectUri = new Uri("http://127.0.0.1:8888/callback");

        var (verifier, challenge) = PKCEUtil.GenerateCodes();

        var loginRequest = new LoginRequest(redirectUri, _clientId, LoginRequest.ResponseType.Code)
        {
            CodeChallengeMethod = "S256",
            CodeChallenge = challenge,
            Scope = RequiredScopes
        };

        var loginUri = loginRequest.ToUri();

        using var listener = new HttpListener();

        listener.Prefixes.Add("http://127.0.0.1:8888/");
        listener.Start();

        Process.Start(new ProcessStartInfo
        {
            FileName = loginUri.ToString(),
            UseShellExecute = true
        });

        var context = await listener.GetContextAsync();

        string? code = context.Request.QueryString["code"];
        string? error = context.Request.QueryString["error"];

        const string Response = "Spotify authentication complete. You can close this window.";

        byte[] buffer = System.Text.Encoding.UTF8.GetBytes(Response);

        context.Response.ContentLength64 = buffer.Length;
        await context.Response.OutputStream.WriteAsync(buffer);
        context.Response.Close();

        if (!string.IsNullOrEmpty(error))
        {
            throw new InvalidOperationException($"Spotify authentication failed: {error}");
        }

        if (string.IsNullOrEmpty(code))
        {
            throw new InvalidOperationException("Spotify did not return an authorization code.");
        }

        var token = await new OAuthClient().RequestToken(
            new PKCETokenRequest(_clientId, code, redirectUri, verifier));

        await File.WriteAllTextAsync(
            _tokenPath,
            JsonSerializer.Serialize(token));

        return token;
    }

    public async Task<SpotifyClient> CreateClientAsync()
    {
        var token = await AuthenticateAsync();

        if (string.IsNullOrWhiteSpace(token.RefreshToken))
        {
            throw new InvalidOperationException(
                "Spotify refresh token is missing. Please authenticate again.");
        }

        string refreshToken = token.RefreshToken;
        string grantedScope = token.Scope;

        var authenticator = new PKCEAuthenticator(_clientId, token);

        authenticator.TokenRefreshed += (_, refreshedToken) =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(refreshedToken.RefreshToken))
                {
                    refreshedToken.RefreshToken = refreshToken;
                }
                else
                {
                    refreshToken = refreshedToken.RefreshToken;
                }

                // OAuth refresh responses may omit an unchanged scope.
                if (string.IsNullOrWhiteSpace(refreshedToken.Scope))
                {
                    refreshedToken.Scope = grantedScope;
                }
                else
                {
                    grantedScope = refreshedToken.Scope;
                }

                string json = JsonSerializer.Serialize(refreshedToken);
                string temporaryPath = _tokenPath + ".tmp";

                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, _tokenPath, true);

            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Spotify token save failed: {ex}");
            }
        };

        var config = SpotifyClientConfig.CreateDefault()
            .WithAuthenticator(authenticator);

        return new SpotifyClient(config);
    }
}
