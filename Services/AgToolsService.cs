using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using APISwitch.Models;

namespace APISwitch.Services;

public static class AgToolsService
{
    public static string ToolsBaseDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".antigravity_tools");

    public static string AccountsJsonPath => Path.Combine(ToolsBaseDir, "accounts.json");
    public static string AccountsDetailDir => Path.Combine(ToolsBaseDir, "accounts");

    public static string GeminiCredsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "oauth_creds.json");

    public static bool IsInstalled()
    {
        return Directory.Exists(ToolsBaseDir) && File.Exists(AccountsJsonPath);
    }

    public static async Task<List<Profile>> ImportAccountsAsync()
    {
        var imported = new List<Profile>();
        if (!IsInstalled()) return imported;

        try
        {
            var indexJson = await File.ReadAllTextAsync(AccountsJsonPath);
            using var doc = JsonDocument.Parse(indexJson);
            if (!doc.RootElement.TryGetProperty("accounts", out var accountsElem))
                return imported;

            string? currentId = doc.RootElement.TryGetProperty("current_account_id", out var curElem)
                ? curElem.GetString()
                : null;

            foreach (var acc in accountsElem.EnumerateArray())
            {
                var id = acc.TryGetProperty("id", out var idElem) ? idElem.GetString() : null;
                var email = acc.TryGetProperty("email", out var emElem) ? emElem.GetString() : null;
                var name = acc.TryGetProperty("name", out var nmElem) ? nmElem.GetString() : null;

                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(email)) continue;

                var detailPath = Path.Combine(AccountsDetailDir, $"{id}.json");
                var profile = new Profile
                {
                    Name = !string.IsNullOrWhiteSpace(name) ? name : email,
                    Email = email,
                    CapturedAtUtc = DateTime.UtcNow
                };

                if (File.Exists(detailPath))
                {
                    try
                    {
                        var detailText = await File.ReadAllTextAsync(detailPath);
                        ParseDetailJson(profile, detailText);
                    }
                    catch { }
                }

                if (id == currentId)
                {
                    profile.IsCurrent = true;
                }

                var existing = ProfileStore.Load().FirstOrDefault(p => p.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    profile.FilePath = existing.FilePath;
                    if (existing.Values != null && existing.Values.Count > 0)
                    {
                        profile.Values = existing.Values;
                    }
                    if (existing.IsPaidSubscription.HasValue && !profile.IsPaidSubscription.HasValue)
                    {
                        profile.IsPaidSubscription = existing.IsPaidSubscription;
                    }
                    if (existing.IsActivated.HasValue)
                    {
                        profile.IsActivated = existing.IsActivated;
                        profile.ActivatedAt = existing.ActivatedAt;
                        profile.ActivationLatencyMs = existing.ActivationLatencyMs;
                        profile.ActivationError = existing.ActivationError;
                    }
                    if (existing.QuotaExhausted)
                    {
                        profile.QuotaExhausted = existing.QuotaExhausted;
                        profile.QuotaExhaustedResetAt = existing.QuotaExhaustedResetAt;
                    }
                }

                if (profile.Values.Count == 0 && !string.IsNullOrEmpty(profile.AccessToken) && !string.IsNullOrEmpty(profile.RefreshToken))
                {
                    profile.Values = AgAuthHelper.BuildAuthValues(profile);
                }

                ProfileStore.Save(profile);
                imported.Add(profile);
            }
        }
        catch { }

        return imported;
    }

    public static void ParseDetailJson(Profile profile, string json, DateTime? nowUtcOverride = null)
    {
        try
        {
            var nowUtc = nowUtcOverride ?? DateTime.UtcNow;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("token", out var token))
            {
                if (token.TryGetProperty("access_token", out var at))
                    profile.AccessToken = at.GetString();
                if (token.TryGetProperty("refresh_token", out var rt))
                    profile.RefreshToken = rt.GetString();
                if (token.TryGetProperty("id_token", out var it))
                    profile.IdToken = it.GetString();
                if (token.TryGetProperty("expiry_timestamp", out var exp) && exp.TryGetInt64(out var expTs))
                    profile.ExpiryTimestamp = expTs;
            }

            if (root.TryGetProperty("device_profile", out var dpElem))
            {
                profile.DeviceProfile = new DeviceProfile
                {
                    MachineId = dpElem.TryGetProperty("machine_id", out var mid) ? mid.GetString() : null,
                    MacMachineId = dpElem.TryGetProperty("mac_machine_id", out var mmid) ? mmid.GetString() : null,
                    DevDeviceId = dpElem.TryGetProperty("dev_device_id", out var ddid) ? ddid.GetString() : null,
                    SqmId = dpElem.TryGetProperty("sqm_id", out var sqm) ? sqm.GetString() : null,
                };
            }

            if (root.TryGetProperty("quota", out var quota))
            {
                if (quota.TryGetProperty("subscription_tier", out var tier))
                {
                    profile.SubscriptionTier = tier.GetString();
                    profile.Plan = profile.SubscriptionTier;
                }

                if (quota.TryGetProperty("last_updated", out var lu) && lu.TryGetInt64(out var luTs))
                {
                    profile.QuotaUpdatedAt = DateTimeOffset.FromUnixTimeSeconds(luTs).UtcDateTime;
                }

                if (quota.TryGetProperty("quota_groups", out var groups))
                {
                    foreach (var group in groups.EnumerateArray())
                    {
                        var groupName = group.TryGetProperty("display_name", out var gn) ? gn.GetString() ?? "" : "";
                        bool isArgonGroup = groupName.Contains("Argon", StringComparison.OrdinalIgnoreCase);
                        bool is3pGroup = groupName.Contains("Claude", StringComparison.OrdinalIgnoreCase) || groupName.Contains("GPT", StringComparison.OrdinalIgnoreCase);

                        if (!group.TryGetProperty("buckets", out var buckets)) continue;
                        foreach (var bucket in buckets.EnumerateArray())
                        {
                            var bId = bucket.TryGetProperty("bucket_id", out var bid) ? bid.GetString() ?? "" :
                                      (bucket.TryGetProperty("bucketId", out var bid2) ? bid2.GetString() ?? "" : "");
                            var win = bucket.TryGetProperty("window", out var w) ? w.GetString() ?? "" : "";
                            string? rTime = bucket.TryGetProperty("reset_time", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() :
                                            (bucket.TryGetProperty("resetTime", out var rt2) && rt2.ValueKind == JsonValueKind.String ? rt2.GetString() : null);

                            double? resolvedFrac = null;
                            if (bucket.TryGetProperty("remaining_fraction", out var f) && f.TryGetDouble(out var fd))
                                resolvedFrac = Math.Clamp(fd, 0.0, 1.0);
                            else if (bucket.TryGetProperty("remainingFraction", out var f2) && f2.TryGetDouble(out var fd2))
                                resolvedFrac = Math.Clamp(fd2, 0.0, 1.0);
                            else if (!string.IsNullOrWhiteSpace(rTime) &&
                                     AgQuotaService.ParseResetUtc(rTime) is { } rUtc &&
                                     rUtc > nowUtc.AddMinutes(-5))
                                resolvedFrac = 0.0;

                            if (!resolvedFrac.HasValue) continue;
                            double frac = resolvedFrac.Value;

                            bool is5h = bId.Contains("5h", StringComparison.OrdinalIgnoreCase) || win.Equals("5h", StringComparison.OrdinalIgnoreCase);
                            bool isWeekly = bId.Contains("weekly", StringComparison.OrdinalIgnoreCase) || win.Equals("weekly", StringComparison.OrdinalIgnoreCase);
                            bool isArgon = isArgonGroup || bId.Contains("argon", StringComparison.OrdinalIgnoreCase);

                            if (isArgon)
                            {
                                if (is5h)
                                {
                                    profile.QuotaArgon5hFraction = frac;
                                    profile.QuotaArgon5hResetTime = rTime;
                                }
                                else if (isWeekly)
                                {
                                    profile.QuotaArgonWeeklyFraction = frac;
                                    profile.QuotaArgonWeeklyResetTime = rTime;
                                }
                            }
                            else if (bId.StartsWith("3p", StringComparison.OrdinalIgnoreCase) || is3pGroup)
                            {
                                if (is5h)
                                {
                                    profile.Quota3p5hFraction = frac;
                                    profile.Quota3p5hResetTime = rTime;
                                }
                                else if (isWeekly)
                                {
                                    profile.Quota3pWeeklyFraction = frac;
                                    profile.Quota3pWeeklyResetTime = rTime;
                                }
                            }
                            else
                            {
                                if (is5h)
                                {
                                    profile.Quota5hFraction = frac;
                                    profile.Quota5hResetTime = rTime;
                                }
                                else if (isWeekly)
                                {
                                    profile.QuotaWeeklyFraction = frac;
                                    profile.QuotaWeeklyResetTime = rTime;
                                }
                            }
                        }
                    }
                }

                if (profile.QuotaWeeklyFraction == null && quota.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in modelsArr.EnumerateArray())
                    {
                        var mName = m.TryGetProperty("name", out var mn) ? mn.GetString() ?? "" : "";
                        if (mName.Contains("flash", StringComparison.OrdinalIgnoreCase) || mName.Contains("pro", StringComparison.OrdinalIgnoreCase))
                        {
                            if (m.TryGetProperty("percentage", out var p) && p.TryGetDouble(out var pd))
                            {
                                profile.QuotaWeeklyFraction = pd / 100.0;
                            }
                            if (m.TryGetProperty("reset_time", out var rt))
                            {
                                profile.QuotaWeeklyResetTime = rt.GetString();
                            }
                            if (profile.QuotaWeeklyFraction.HasValue) break;
                        }
                    }
                }

                if (!profile.IsProTier)
                {
                    profile.Quota5hFraction = null;
                    profile.Quota5hResetTime = null;
                    profile.Quota3p5hFraction = null;
                    profile.Quota3p5hResetTime = null;
                    profile.QuotaArgon5hFraction = null;
                    profile.QuotaArgon5hResetTime = null;
                }
                else if (profile.QuotaArgonWeeklyFraction.HasValue || profile.QuotaArgon5hFraction.HasValue)
                {
                    profile.IsPaidSubscription = true;
                }
            }
        }
        catch { }
    }

    public const string CredTargetName = "gemini:antigravity";
    public const string CredUserName = "antigravity";
    private const string DefaultWriterId = "gWSXHqikCkBTlM3ukNgQF0j1KYZ7_i1CimRQJIFxY0A";

    public sealed record SystemCredSnapshot(
        string? Email,
        string? AccessToken,
        string? RefreshToken,
        string? IdToken,
        long? ExpiryUnixSec,
        string? WriterId);

    public static string BuildCredentialManagerJson(Profile profile, string? existingWriterId = null)
    {
        long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long expSec = profile.ExpiryTimestamp.HasValue && profile.ExpiryTimestamp.Value > nowSec
            ? profile.ExpiryTimestamp.Value
            : nowSec + 3600;
        long expiresIn = Math.Max(60L, expSec - nowSec);
        var expiryIso = DateTimeOffset.FromUnixTimeSeconds(expSec)
            .ToLocalTime()
            .ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz");

        var tokenNode = new JsonObject
        {
            ["access_token"] = profile.AccessToken ?? "",
            ["token_type"] = "Bearer",
            ["refresh_token"] = profile.RefreshToken ?? "",
            ["expiry"] = expiryIso,
            ["expires_in"] = expiresIn
        };

        var credManagerObj = new JsonObject
        {
            ["token"] = tokenNode,
            ["auth_method"] = "consumer",
            ["id_token_email"] = profile.Email ?? "",
            ["writer_id"] = !string.IsNullOrWhiteSpace(existingWriterId) ? existingWriterId : DefaultWriterId
        };

        if (!string.IsNullOrEmpty(profile.IdToken))
        {
            credManagerObj["id_token"] = profile.IdToken;
        }

        return credManagerObj.ToJsonString();
    }

    public static SystemCredSnapshot? ParseCredentialManagerJson(string? json, string? fallbackEmail = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string? accessToken = null;
            string? refreshToken = null;
            long? expiryUnixSec = null;

            if (root.TryGetProperty("token", out var tokenElem) && tokenElem.ValueKind == JsonValueKind.Object)
            {
                if (tokenElem.TryGetProperty("access_token", out var at) && at.ValueKind == JsonValueKind.String)
                    accessToken = at.GetString();
                if (tokenElem.TryGetProperty("refresh_token", out var rt) && rt.ValueKind == JsonValueKind.String)
                    refreshToken = rt.GetString();
                if (tokenElem.TryGetProperty("expiry", out var exp) && exp.ValueKind == JsonValueKind.String)
                {
                    if (DateTimeOffset.TryParse(exp.GetString(), out var dto))
                        expiryUnixSec = dto.ToUnixTimeSeconds();
                }
                if (!expiryUnixSec.HasValue && tokenElem.TryGetProperty("expires_in", out var expIn) && expIn.TryGetInt64(out var secs) && secs > 0)
                {
                    expiryUnixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + secs;
                }
            }

            if (string.IsNullOrEmpty(accessToken) && string.IsNullOrEmpty(refreshToken))
                return null;

            string? email = root.TryGetProperty("id_token_email", out var em) && em.ValueKind == JsonValueKind.String
                ? em.GetString()
                : null;
            string? idToken = root.TryGetProperty("id_token", out var idt) && idt.ValueKind == JsonValueKind.String
                ? idt.GetString()
                : null;
            string? writerId = root.TryGetProperty("writer_id", out var wid) && wid.ValueKind == JsonValueKind.String
                ? wid.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(email) && !string.IsNullOrEmpty(idToken))
            {
                email = TryDecodeEmailFromJwt(idToken);
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                email = fallbackEmail;
            }

            return new SystemCredSnapshot(email, accessToken, refreshToken, idToken, expiryUnixSec, writerId);
        }
        catch
        {
            return null;
        }
    }

    static string? TryDecodeEmailFromJwt(string jwt)
    {
        try
        {
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("email", out var em) && em.ValueKind == JsonValueKind.String)
                return em.GetString();
        }
        catch { }
        return null;
    }

    public static string? ReadHubLastLoginEmail()
    {
        try
        {
            var path = AgPaths.HubAppStoragePath;
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("agy.onboarding.lastLoginUsername", out var val) &&
                val.ValueKind == JsonValueKind.String)
            {
                var email = val.GetString();
                return string.IsNullOrWhiteSpace(email) ? null : email.Trim();
            }
        }
        catch { }
        return null;
    }

    public static void WriteHubLastLoginEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        try
        {
            var path = AgPaths.HubAppStoragePath;
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return;
            if (!File.Exists(path) && !Directory.Exists(dir)) return;

            JsonObject obj;
            if (File.Exists(path))
            {
                var parsed = JsonNode.Parse(File.ReadAllText(path));
                obj = parsed as JsonObject ?? new JsonObject();
            }
            else
            {
                obj = new JsonObject();
            }

            obj["agy.onboarding.lastLoginUsername"] = email.Trim();
            var tmpPath = path + ".tmp";
            File.WriteAllText(tmpPath, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmpPath, path, overwrite: true);
        }
        catch { }
    }

    public static string? CaptureCurrentActiveCredentialsToStore()
    {
        var hubEmail = ReadHubLastLoginEmail();
        if (AgPaths.IsSandboxed)
            return hubEmail;

        // 若当前正处于 AgCliService 后台激活其他闲置账号的临时换绑期，严禁把被激活账号误回采为当前活跃账号
        if (AgHookService.TryGetActiveCliSwapGuard(out var guardedRealEmail, out _))
        {
            return !string.IsNullOrWhiteSpace(guardedRealEmail) ? guardedRealEmail : hubEmail;
        }

        var rawCred = CredentialManager.ReadCredential(CredTargetName);
        var snap = ParseCredentialManagerJson(rawCred, hubEmail);
        if (snap == null || string.IsNullOrWhiteSpace(snap.Email))
            return hubEmail;

        try
        {
            var email = snap.Email.Trim();
            // 当用户在 Antigravity IDE 内部自行切号导致 gemini:antigravity 与 app_storage.json 不一致时，同步修正 app_storage.json
            if (!string.Equals(email, hubEmail, StringComparison.OrdinalIgnoreCase))
            {
                WriteHubLastLoginEmail(email);
            }
            var profiles = ProfileStore.Load();
            var existing = profiles.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Email) &&
                p.Email.Equals(email, StringComparison.OrdinalIgnoreCase));

            bool isNew = existing == null;
            var profile = existing ?? new Profile
            {
                Name = email,
                Email = email,
                CapturedAtUtc = DateTime.UtcNow
            };

            bool changed = isNew;
            if (!string.IsNullOrEmpty(snap.RefreshToken) &&
                !string.Equals(profile.RefreshToken, snap.RefreshToken, StringComparison.Ordinal))
            {
                profile.RefreshToken = snap.RefreshToken;
                changed = true;
            }

            bool incomingAccessIsNewer = !string.IsNullOrEmpty(snap.AccessToken) &&
                (!profile.ExpiryTimestamp.HasValue
                 || (snap.ExpiryUnixSec.HasValue && snap.ExpiryUnixSec.Value > profile.ExpiryTimestamp.Value)
                 || string.IsNullOrEmpty(profile.AccessToken)
                 || changed);

            if (incomingAccessIsNewer && !string.Equals(profile.AccessToken, snap.AccessToken, StringComparison.Ordinal))
            {
                profile.AccessToken = snap.AccessToken;
                changed = true;
            }

            if (snap.ExpiryUnixSec.HasValue &&
                (!profile.ExpiryTimestamp.HasValue || snap.ExpiryUnixSec.Value > profile.ExpiryTimestamp.Value || changed))
            {
                profile.ExpiryTimestamp = snap.ExpiryUnixSec.Value;
                changed = true;
            }

            if (!string.IsNullOrEmpty(snap.IdToken) &&
                !string.Equals(profile.IdToken, snap.IdToken, StringComparison.Ordinal))
            {
                profile.IdToken = snap.IdToken;
                changed = true;
            }

            if (changed)
            {
                profile.ActivationError = null;
                profile.CapturedAtUtc = DateTime.UtcNow;
                var authValues = AgAuthHelper.BuildAuthValues(profile);
                if (authValues.TryGetValue(AgState.KeyOauthToken, out var otVal))
                    profile.Values[AgState.KeyOauthToken] = otVal;
                if (authValues.TryGetValue(AgState.KeyUserStatus, out var usVal))
                    profile.Values[AgState.KeyUserStatus] = usVal;
                ProfileStore.Save(profile);
            }

            return email;
        }
        catch
        {
            return snap.Email ?? hubEmail;
        }
    }

    public static async Task ApplySystemCredentialsAsync(Profile profile)
    {
        _ = await TryApplySystemCredentialsAsync(profile, forceTokenRefresh: false, syncIdeMeta: true);
    }

    public static async Task<(bool Ok, bool AuthExpired, string? Error)> TryApplySystemCredentialsAsync(
        Profile profile, bool forceTokenRefresh = false, bool syncIdeMeta = true)
    {
        // 1. Ensure access token is fresh and verified before touching system credentials
        if (!string.IsNullOrEmpty(profile.RefreshToken) || forceTokenRefresh)
        {
            var (ok, authExpired, err) = await AgQuotaService.EnsureFreshTokenDetailedAsync(
                profile, forceRefresh: forceTokenRefresh, syncSystemCreds: false);
            if (!ok || string.IsNullOrEmpty(profile.AccessToken))
            {
                return (false, authExpired, err ?? I18nService.T("AgQ.ErrTokenRefresh"));
            }
        }
        else if (string.IsNullOrEmpty(profile.AccessToken))
        {
            return (false, true, I18nService.T("AgQ.ErrNoCredentials"));
        }

        var written = await WriteSystemCredentialFilesOnlyAsync(profile, syncIdeMeta);
        return written
            ? (true, false, null)
            : (false, false, "Failed to write Windows Credential Manager entry");
    }

    public static async Task<bool> WriteSystemCredentialFilesOnlyAsync(Profile profile, bool syncIdeMeta = true)
    {
        bool credWritten = true;

        // 2. Write ~/.gemini/oauth_creds.json and Windows Credential Manager: gemini:antigravity (skip real host state when sandboxed)
        if (!AgPaths.IsSandboxed)
        {
            try
            {
                var dir = Path.GetDirectoryName(GeminiCredsPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                long expiryMs = profile.ExpiryTimestamp.HasValue
                    ? profile.ExpiryTimestamp.Value * 1000
                    : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3600_000;

                var credsObj = new JsonObject
                {
                    ["access_token"] = profile.AccessToken ?? "",
                    ["refresh_token"] = profile.RefreshToken ?? "",
                    ["token_type"] = "Bearer",
                    ["expiry_date"] = expiryMs,
                    ["id_token"] = profile.IdToken ?? "",
                    ["scope"] = AgAuthFlow.DefaultOAuthScopes
                };

                await File.WriteAllTextAsync(GeminiCredsPath, credsObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }

            try
            {
                var existingSnap = ParseCredentialManagerJson(CredentialManager.ReadCredential(CredTargetName));
                var payload = BuildCredentialManagerJson(profile, existingSnap?.WriterId);
                credWritten = CredentialManager.WriteCredential(CredTargetName, CredUserName, payload);
            }
            catch
            {
                credWritten = false;
            }
        }

        if (syncIdeMeta)
        {
            // 3. Sync Hub onboarding lastLoginUsername in app_storage.json
            WriteHubLastLoginEmail(profile.Email);

            // 4. Update .antigravity_tools/accounts.json current_account_id if applicable
            if (!AgPaths.IsSandboxed)
            {
                try
                {
                    if (File.Exists(AccountsJsonPath))
                    {
                        var text = await File.ReadAllTextAsync(AccountsJsonPath);
                        var node = JsonNode.Parse(text);
                        if (node is JsonObject obj && obj.TryGetPropertyValue("accounts", out var accNode) && accNode is JsonArray arr)
                        {
                            foreach (var item in arr)
                            {
                                if (item is JsonObject itemObj &&
                                    itemObj.TryGetPropertyValue("email", out var emailVal) &&
                                    profile.Email.Equals(emailVal?.ToString(), StringComparison.OrdinalIgnoreCase))
                                {
                                    if (itemObj.TryGetPropertyValue("id", out var idVal) && idVal != null)
                                    {
                                        obj["current_account_id"] = idVal.ToString();
                                        await File.WriteAllTextAsync(AccountsJsonPath, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // 5. Sync virtual device profile with storage.json
            await SyncStorageDeviceProfileAsync(profile);
        }

        return credWritten;
    }

    public static async Task SyncStorageDeviceProfileAsync(Profile profile)
    {
        try
        {
            var dp = profile.DeviceProfile;
            if (dp == null && Directory.Exists(AccountsDetailDir))
            {
                foreach (var file in Directory.GetFiles(AccountsDetailDir, "*.json"))
                {
                    try
                    {
                        var txt = await File.ReadAllTextAsync(file);
                        using var doc = JsonDocument.Parse(txt);
                        if (doc.RootElement.TryGetProperty("email", out var em) &&
                            profile.Email.Equals(em.GetString(), StringComparison.OrdinalIgnoreCase) &&
                            doc.RootElement.TryGetProperty("device_profile", out var dpElem))
                        {
                            dp = new DeviceProfile
                            {
                                MachineId = dpElem.TryGetProperty("machine_id", out var mid) ? mid.GetString() : null,
                                MacMachineId = dpElem.TryGetProperty("mac_machine_id", out var mmid) ? mmid.GetString() : null,
                                DevDeviceId = dpElem.TryGetProperty("dev_device_id", out var ddid) ? ddid.GetString() : null,
                                SqmId = dpElem.TryGetProperty("sqm_id", out var sqm) ? sqm.GetString() : null,
                            };
                            profile.DeviceProfile = dp;
                            break;
                        }
                    }
                    catch { }
                }
            }

            if (dp == null) return;

            foreach (var userDir in AgPaths.CandidateUserDirs)
            {
                var storageJson = Path.Combine(userDir, "User", "globalStorage", "storage.json");
                if (!File.Exists(storageJson)) continue;

                var text = await File.ReadAllTextAsync(storageJson);
                var node = JsonNode.Parse(text);
                if (node is JsonObject obj)
                {
                    if (!string.IsNullOrEmpty(dp.MachineId)) obj["telemetry.machineId"] = dp.MachineId;
                    if (!string.IsNullOrEmpty(dp.MacMachineId)) obj["telemetry.macMachineId"] = dp.MacMachineId;
                    if (!string.IsNullOrEmpty(dp.DevDeviceId)) obj["telemetry.devDeviceId"] = dp.DevDeviceId;
                    if (!string.IsNullOrEmpty(dp.SqmId)) obj["telemetry.sqmId"] = dp.SqmId;

                    await File.WriteAllTextAsync(storageJson, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// 将从官方拉取到的最新配额信息同步回写到 ~/.antigravity_tools/accounts/*.json，确保与 Antigravity Tools 插件完全一致
    /// </summary>
    public static async Task SyncQuotaToToolsAsync(Profile profile, string? quotaSummaryJson, string? availableModelsJson = null)
    {
        if (!Directory.Exists(AccountsDetailDir)) return;

        try
        {
            string? targetFile = null;
            JsonObject? targetObj = null;

            foreach (var file in Directory.GetFiles(AccountsDetailDir, "*.json"))
            {
                try
                {
                    var text = await File.ReadAllTextAsync(file);
                    var node = JsonNode.Parse(text);
                    if (node is JsonObject obj &&
                        obj.TryGetPropertyValue("email", out var emVal) &&
                        profile.Email.Equals(emVal?.ToString(), StringComparison.OrdinalIgnoreCase))
                    {
                        targetFile = file;
                        targetObj = obj;
                        break;
                    }
                }
                catch { }
            }

            if (targetFile == null || targetObj == null) return;

            if (!targetObj.TryGetPropertyValue("quota", out var quotaNode) || quotaNode is not JsonObject quotaObj)
            {
                quotaObj = new JsonObject();
                targetObj["quota"] = quotaObj;
            }

            var nowUtc = DateTime.UtcNow;
            quotaObj["last_updated"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!string.IsNullOrEmpty(profile.SubscriptionTier))
            {
                quotaObj["subscription_tier"] = profile.SubscriptionTier;
            }

            if (!string.IsNullOrEmpty(quotaSummaryJson))
            {
                using var doc = JsonDocument.Parse(quotaSummaryJson);
                if (doc.RootElement.TryGetProperty("groups", out var groupsElem))
                {
                    var groupsArr = new JsonArray();
                    foreach (var g in groupsElem.EnumerateArray())
                    {
                        var gObj = new JsonObject
                        {
                            ["display_name"] = g.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? "" : "",
                            ["description"] = g.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : ""
                        };
                        var bucketsArr = new JsonArray();
                        if (g.TryGetProperty("buckets", out var bElem))
                        {
                            foreach (var b in bElem.EnumerateArray())
                            {
                                var rtRaw = b.TryGetProperty("resetTime", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() : null;
                                var resolvedFrac = AgQuotaService.TryResolveBucketFraction(b, "remainingFraction", rtRaw, nowUtc);
                                if (!resolvedFrac.HasValue) continue;
                                var bObj = new JsonObject
                                {
                                    ["bucket_id"] = b.TryGetProperty("bucketId", out var bid) ? bid.GetString() ?? "" : "",
                                    ["window"] = b.TryGetProperty("window", out var w) ? w.GetString() ?? "" : "",
                                    ["remaining_fraction"] = resolvedFrac.Value,
                                    ["reset_time"] = rtRaw ?? "",
                                    ["display_name"] = b.TryGetProperty("displayName", out var bdn) ? bdn.GetString() ?? "" : "",
                                    ["description"] = b.TryGetProperty("description", out var bdesc) ? bdesc.GetString() ?? "" : ""
                                };
                                bucketsArr.Add(bObj);
                            }
                        }
                        gObj["buckets"] = bucketsArr;
                        groupsArr.Add(gObj);
                    }
                    quotaObj["quota_groups"] = groupsArr;
                }
            }
            else
            {
                // 手动兜底构建配额组
                var groupsArr = new JsonArray();
                var geminiBuckets = new JsonArray();
                if (profile.QuotaWeeklyFraction.HasValue)
                {
                    geminiBuckets.Add(new JsonObject
                    {
                        ["bucket_id"] = "gemini-weekly",
                        ["window"] = "weekly",
                        ["remaining_fraction"] = profile.QuotaWeeklyFraction.Value,
                        ["reset_time"] = profile.QuotaWeeklyResetTime ?? "",
                        ["display_name"] = "Weekly Limit Remaining",
                        ["description"] = "You have used some of your weekly limit, it will fully refresh in 6 days."
                    });
                }
                if (profile.IsProTier && profile.Quota5hFraction.HasValue)
                {
                    geminiBuckets.Add(new JsonObject
                    {
                        ["bucket_id"] = "gemini-5h",
                        ["window"] = "5h",
                        ["remaining_fraction"] = profile.Quota5hFraction.Value,
                        ["reset_time"] = profile.Quota5hResetTime ?? "",
                        ["display_name"] = "Five Hour Limit Remaining"
                    });
                }
                if (geminiBuckets.Count > 0)
                {
                    groupsArr.Add(new JsonObject
                    {
                        ["display_name"] = "Gemini Models",
                        ["description"] = "Models within this group: Gemini Flash, Gemini Pro",
                        ["buckets"] = geminiBuckets
                    });
                }

                if (profile.Quota3pWeeklyFraction.HasValue)
                {
                    var p3Buckets = new JsonArray
                    {
                        new JsonObject
                        {
                            ["bucket_id"] = "3p-weekly",
                            ["window"] = "weekly",
                            ["remaining_fraction"] = profile.Quota3pWeeklyFraction.Value,
                            ["reset_time"] = profile.Quota3pWeeklyResetTime ?? "",
                            ["display_name"] = "Weekly Limit Remaining"
                        }
                    };
                    if (profile.IsProTier && profile.Quota3p5hFraction.HasValue)
                    {
                        p3Buckets.Add(new JsonObject
                        {
                            ["bucket_id"] = "3p-5h",
                            ["window"] = "5h",
                            ["remaining_fraction"] = profile.Quota3p5hFraction.Value,
                            ["reset_time"] = profile.Quota3p5hResetTime ?? "",
                            ["display_name"] = "Five Hour Limit Remaining"
                        });
                    }
                    groupsArr.Add(new JsonObject
                    {
                        ["display_name"] = "Claude and GPT models",
                        ["description"] = "Models within this group: Claude Opus, Claude Sonnet, GPT-OSS",
                        ["buckets"] = p3Buckets
                    });
                }
                quotaObj["quota_groups"] = groupsArr;
            }

            if (!string.IsNullOrEmpty(availableModelsJson))
            {
                using var doc = JsonDocument.Parse(availableModelsJson);
                if (doc.RootElement.TryGetProperty("models", out var modelsElem))
                {
                    if (quotaObj.TryGetPropertyValue("models", out var existModels) && existModels is JsonArray mArr)
                    {
                        foreach (var mNode in mArr)
                        {
                            if (mNode is JsonObject mObj && mObj.TryGetPropertyValue("name", out var mNameVal))
                            {
                                var mName = mNameVal?.ToString();
                                if (!string.IsNullOrEmpty(mName) && modelsElem.TryGetProperty(mName, out var mProp))
                                {
                                    if (mProp.TryGetProperty("quotaInfo", out var qInfo))
                                    {
                                        var mResetRaw = qInfo.TryGetProperty("resetTime", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() : null;
                                        var mFrac = AgQuotaService.TryResolveBucketFraction(qInfo, "remainingFraction", mResetRaw, nowUtc);
                                        if (mFrac.HasValue)
                                            mObj["percentage"] = (int)Math.Round(mFrac.Value * 100);
                                        if (mResetRaw != null)
                                            mObj["reset_time"] = mResetRaw;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            await File.WriteAllTextAsync(targetFile, targetObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    /// <summary>
    /// 将指定账号列表序列化为跨设备通用 JSON 数组：
    /// 既包含顶层 email + refresh_token 与嵌套 token / device_profile / quota（可直接被其他设备的 Antigravity Tools 导入），
    /// 又包含 apiswitch_meta 扩展元数据（供其他设备的 APISwitch 100% 无损还原订阅档位、结算日与本地授权载荷）。
    /// </summary>
    public static string ExportAccountsToJsonString(IEnumerable<Profile> profiles)
    {
        var arr = new JsonArray();
        foreach (var p in profiles)
        {
            if (p == null) continue;
            string email = (p.Email ?? "").Trim();
            if (string.IsNullOrEmpty(email) && string.IsNullOrWhiteSpace(p.RefreshToken) && (p.Values == null || p.Values.Count == 0))
                continue;

            var idBytes = System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(email.ToLowerInvariant()));
            string stableId = new Guid(idBytes).ToString();

            var tokenObj = new JsonObject
            {
                ["access_token"] = p.AccessToken ?? "",
                ["refresh_token"] = p.RefreshToken ?? "",
                ["id_token"] = p.IdToken ?? "",
                ["token_type"] = "Bearer",
                ["expiry_timestamp"] = p.ExpiryTimestamp ?? 0L
            };

            var groupsArr = new JsonArray();
            var gemBuckets = new JsonArray();
            if (p.QuotaWeeklyFraction.HasValue)
            {
                gemBuckets.Add(new JsonObject
                {
                    ["bucket_id"] = "gemini-weekly",
                    ["window"] = "weekly",
                    ["remaining_fraction"] = p.QuotaWeeklyFraction.Value,
                    ["reset_time"] = p.QuotaWeeklyResetTime ?? ""
                });
            }
            if (p.Quota5hFraction.HasValue)
            {
                gemBuckets.Add(new JsonObject
                {
                    ["bucket_id"] = "gemini-5h",
                    ["window"] = "5h",
                    ["remaining_fraction"] = p.Quota5hFraction.Value,
                    ["reset_time"] = p.Quota5hResetTime ?? ""
                });
            }
            if (gemBuckets.Count > 0)
            {
                groupsArr.Add(new JsonObject
                {
                    ["display_name"] = "Gemini Models",
                    ["buckets"] = gemBuckets
                });
            }

            var p3Buckets = new JsonArray();
            if (p.Quota3pWeeklyFraction.HasValue)
            {
                p3Buckets.Add(new JsonObject
                {
                    ["bucket_id"] = "3p-weekly",
                    ["window"] = "weekly",
                    ["remaining_fraction"] = p.Quota3pWeeklyFraction.Value,
                    ["reset_time"] = p.Quota3pWeeklyResetTime ?? ""
                });
            }
            if (p.Quota3p5hFraction.HasValue)
            {
                p3Buckets.Add(new JsonObject
                {
                    ["bucket_id"] = "3p-5h",
                    ["window"] = "5h",
                    ["remaining_fraction"] = p.Quota3p5hFraction.Value,
                    ["reset_time"] = p.Quota3p5hResetTime ?? ""
                });
            }
            if (p3Buckets.Count > 0)
            {
                groupsArr.Add(new JsonObject
                {
                    ["display_name"] = "Claude and GPT models",
                    ["buckets"] = p3Buckets
                });
            }

            var quotaObj = new JsonObject
            {
                ["subscription_tier"] = p.SubscriptionTier ?? p.Plan ?? "",
                ["last_updated"] = p.QuotaUpdatedAt.HasValue
                    ? new DateTimeOffset(p.QuotaUpdatedAt.Value.ToUniversalTime()).ToUnixTimeSeconds()
                    : 0L,
                ["quota_groups"] = groupsArr
            };

            var metaObj = new JsonObject
            {
                ["plan"] = p.Plan,
                ["auth_state"] = p.AuthState,
                ["is_paid_subscription"] = p.IsPaidSubscription,
                ["billing_cycle_day"] = p.BillingCycleDay,
                ["subscription_start_date"] = p.SubscriptionStartDate?.ToString("yyyy-MM-dd"),
                ["is_current"] = p.IsCurrent
            };
            if (p.Values != null && p.Values.Count > 0)
            {
                var valsNode = new JsonObject();
                foreach (var kv in p.Values)
                    valsNode[kv.Key] = kv.Value;
                metaObj["values"] = valsNode;
            }
            if (p.ModelQuotas != null && p.ModelQuotas.Count > 0)
            {
                metaObj["model_quotas"] = JsonSerializer.SerializeToNode(p.ModelQuotas);
            }

            var item = new JsonObject
            {
                ["id"] = stableId,
                ["email"] = email,
                ["name"] = string.IsNullOrWhiteSpace(p.Name) ? email : p.Name,
                ["refresh_token"] = p.RefreshToken ?? "",
                ["token"] = tokenObj,
                ["quota"] = quotaObj,
                ["apiswitch_meta"] = metaObj
            };

            if (p.DeviceProfile != null)
            {
                item["device_profile"] = new JsonObject
                {
                    ["machine_id"] = p.DeviceProfile.MachineId ?? "",
                    ["mac_machine_id"] = p.DeviceProfile.MacMachineId ?? "",
                    ["dev_device_id"] = p.DeviceProfile.DevDeviceId ?? "",
                    ["sqm_id"] = p.DeviceProfile.SqmId ?? ""
                };
            }

            arr.Add(item);
        }

        return arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static async Task<int> ExportAccountsToFileAsync(IEnumerable<Profile> profiles, string outputPath)
    {
        var list = profiles?.Where(p => p != null).ToList() ?? new List<Profile>();
        if (list.Count == 0) return 0;
        string json = ExportAccountsToJsonString(list);
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(outputPath, json, new UTF8Encoding(false));
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
    }

    public static async Task<List<Profile>> ImportAccountsFromJsonFileAsync(string jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
            return new List<Profile>();
        string json = await File.ReadAllTextAsync(jsonPath);
        return ImportAccountsFromJsonText(json, Path.GetDirectoryName(jsonPath));
    }

    /// <summary>
    /// 从任意兼容 JSON 文本导入账号并写入 ProfileStore：
    /// 支持 1) APISwitch / Tools 批量导出数组 [...]；2) Tools accounts.json 索引对象；3) 单账号详情 JSON 或原生 Profile JSON。
    /// </summary>
    public static List<Profile> ImportAccountsFromJsonText(string json, string? sourceDir = null)
    {
        var imported = new List<Profile>();
        if (string.IsNullOrWhiteSpace(json)) return imported;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var existingByEmail = ProfileStore.Load()
            .Where(p => !string.IsNullOrWhiteSpace(p.Email))
            .GroupBy(p => p.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        void TryImportElement(JsonElement elem, string? currentId)
        {
            if (elem.ValueKind != JsonValueKind.Object) return;
            var p = ParseAnyAccountElement(elem, sourceDir, currentId);
            if (p == null) return;

            if (!string.IsNullOrWhiteSpace(p.Email) && existingByEmail.TryGetValue(p.Email, out var existing))
            {
                MergeWithExisting(p, existing);
            }

            if (p.Values.Count == 0 && !string.IsNullOrEmpty(p.AccessToken) && !string.IsNullOrEmpty(p.RefreshToken))
            {
                p.Values = AgAuthHelper.BuildAuthValues(p);
            }

            ProfileStore.Save(p);
            if (!string.IsNullOrWhiteSpace(p.Email))
                existingByEmail[p.Email] = p;
            imported.Add(p);
        }

        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
                TryImportElement(item, null);
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("accounts", out var accountsElem) && accountsElem.ValueKind == JsonValueKind.Array)
            {
                string? curId = root.TryGetProperty("current_account_id", out var cid) && cid.ValueKind == JsonValueKind.String
                    ? cid.GetString()
                    : null;
                foreach (var item in accountsElem.EnumerateArray())
                    TryImportElement(item, curId);
            }
            else
            {
                TryImportElement(root, null);
            }
        }

        return imported;
    }

    private static Profile? ParseAnyAccountElement(JsonElement elem, string? sourceDir, string? currentId)
    {
        static string? GetStr(JsonElement obj, string prop1, string prop2 = "")
        {
            if (obj.TryGetProperty(prop1, out var v1) && v1.ValueKind == JsonValueKind.String)
                return v1.GetString();
            if (!string.IsNullOrEmpty(prop2) && obj.TryGetProperty(prop2, out var v2) && v2.ValueKind == JsonValueKind.String)
                return v2.GetString();
            return null;
        }

        // 情况 A：原生 APISwitch Profile 序列化结构（大写属性名 Email / RefreshToken / Values）
        if (elem.TryGetProperty("Email", out _) || elem.TryGetProperty("RefreshToken", out _) || elem.TryGetProperty("CapturedAtUtc", out _))
        {
            try
            {
                var direct = JsonSerializer.Deserialize<Profile>(elem.GetRawText());
                if (direct != null && (!string.IsNullOrWhiteSpace(direct.Email) || !string.IsNullOrWhiteSpace(direct.RefreshToken) || direct.Values.Count > 0))
                {
                    if (string.IsNullOrWhiteSpace(direct.Name)) direct.Name = direct.Email;
                    if (direct.CapturedAtUtc == default) direct.CapturedAtUtc = DateTime.UtcNow;
                    return direct;
                }
            }
            catch { }
        }

        string? id = GetStr(elem, "id");
        string? email = GetStr(elem, "email", "id_token_email")?.Trim();
        string? name = GetStr(elem, "name");

        var profile = new Profile
        {
            Email = email ?? "",
            Name = !string.IsNullOrWhiteSpace(name) ? name! : (email ?? ""),
            CapturedAtUtc = DateTime.UtcNow
        };

        // 若是 accounts.json 索引项且同目录存在 accounts/<id>.json，先加载详情文件
        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(sourceDir))
        {
            string siblingDetail = Path.Combine(sourceDir, "accounts", $"{id}.json");
            if (File.Exists(siblingDetail))
            {
                try { ParseDetailJson(profile, File.ReadAllText(siblingDetail)); } catch { }
            }
        }

        // 解析内嵌的 token / device_profile / quota（兼容 Tools 详情与 APISwitch 通用导出）
        ParseDetailJson(profile, elem.GetRawText());

        // 兼容顶层直接携带 refresh_token / access_token / id_token 的精简 Tools 导出或 oauth_creds.json
        string? topRt = GetStr(elem, "refresh_token");
        if (!string.IsNullOrWhiteSpace(topRt) && string.IsNullOrWhiteSpace(profile.RefreshToken))
            profile.RefreshToken = topRt;
        string? topAt = GetStr(elem, "access_token");
        if (!string.IsNullOrWhiteSpace(topAt) && string.IsNullOrWhiteSpace(profile.AccessToken))
            profile.AccessToken = topAt;
        string? topIt = GetStr(elem, "id_token");
        if (!string.IsNullOrWhiteSpace(topIt) && string.IsNullOrWhiteSpace(profile.IdToken))
            profile.IdToken = topIt;

        if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(currentId) && string.Equals(id, currentId, StringComparison.Ordinal))
            profile.IsCurrent = true;

        // 解析 APISwitch 扩展元数据
        if (elem.TryGetProperty("apiswitch_meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("plan", out var pl) && pl.ValueKind == JsonValueKind.String && string.IsNullOrEmpty(profile.Plan))
                profile.Plan = pl.GetString();
            if (meta.TryGetProperty("auth_state", out var aus) && aus.ValueKind == JsonValueKind.String)
                profile.AuthState = aus.GetString();
            if (meta.TryGetProperty("is_paid_subscription", out var paid) && (paid.ValueKind == JsonValueKind.True || paid.ValueKind == JsonValueKind.False))
                profile.IsPaidSubscription = paid.GetBoolean();
            if (meta.TryGetProperty("billing_cycle_day", out var bcd) && bcd.TryGetInt32(out int day) && day is >= 1 and <= 31)
                profile.BillingCycleDay = day;
            if (meta.TryGetProperty("subscription_start_date", out var ssd) && ssd.ValueKind == JsonValueKind.String &&
                DateTime.TryParse(ssd.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var startDt))
                profile.SubscriptionStartDate = startDt;
            if (meta.TryGetProperty("values", out var vals) && vals.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in vals.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { } sv)
                        profile.Values[prop.Name] = sv;
                }
            }
            if (meta.TryGetProperty("model_quotas", out var mqs) && mqs.ValueKind == JsonValueKind.Array)
            {
                try { profile.ModelQuotas = JsonSerializer.Deserialize<List<AgModelQuotaInfo>>(mqs.GetRawText()); } catch { }
            }
        }

        // 若缺少明文邮箱但有 id_token (JWT)，尝试从 JWT payload 解出 email
        if (string.IsNullOrWhiteSpace(profile.Email) && !string.IsNullOrWhiteSpace(profile.IdToken))
        {
            string? jwtEmail = TryExtractEmailFromJwt(profile.IdToken!);
            if (!string.IsNullOrWhiteSpace(jwtEmail))
            {
                profile.Email = jwtEmail!;
                if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = jwtEmail!;
            }
        }

        bool hasCreds = !string.IsNullOrWhiteSpace(profile.RefreshToken) ||
                        !string.IsNullOrWhiteSpace(profile.AccessToken) ||
                        profile.Values.Count > 0;
        if (string.IsNullOrWhiteSpace(profile.Email) && !hasCreds)
            return null;
        if (string.IsNullOrWhiteSpace(profile.Name))
            profile.Name = string.IsNullOrWhiteSpace(profile.Email) ? "Antigravity Account" : profile.Email;

        return profile;
    }

    private static string? TryExtractEmailFromJwt(string jwt)
    {
        try
        {
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            string b64 = parts[1].Replace('-', '+').Replace('_', '/');
            switch (b64.Length % 4)
            {
                case 2: b64 += "=="; break;
                case 3: b64 += "="; break;
            }
            var bytes = Convert.FromBase64String(b64);
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.TryGetProperty("email", out var em) && em.ValueKind == JsonValueKind.String)
                return em.GetString()?.Trim();
        }
        catch { }
        return null;
    }

    private static void MergeWithExisting(Profile incoming, Profile existing)
    {
        incoming.FilePath = existing.FilePath;
        if (string.IsNullOrWhiteSpace(incoming.RefreshToken)) incoming.RefreshToken = existing.RefreshToken;
        if (string.IsNullOrWhiteSpace(incoming.AccessToken)) incoming.AccessToken = existing.AccessToken;
        if (string.IsNullOrWhiteSpace(incoming.IdToken)) incoming.IdToken = existing.IdToken;
        if (!incoming.ExpiryTimestamp.HasValue || incoming.ExpiryTimestamp.Value <= 0) incoming.ExpiryTimestamp = existing.ExpiryTimestamp;
        if (incoming.DeviceProfile == null) incoming.DeviceProfile = existing.DeviceProfile;
        if (string.IsNullOrWhiteSpace(incoming.SubscriptionTier)) incoming.SubscriptionTier = existing.SubscriptionTier;
        if (string.IsNullOrWhiteSpace(incoming.Plan)) incoming.Plan = existing.Plan;
        if (!incoming.IsPaidSubscription.HasValue) incoming.IsPaidSubscription = existing.IsPaidSubscription;
        if (!incoming.BillingCycleDay.HasValue) incoming.BillingCycleDay = existing.BillingCycleDay;
        if (!incoming.SubscriptionStartDate.HasValue) incoming.SubscriptionStartDate = existing.SubscriptionStartDate;
        if (incoming.Values.Count == 0 && existing.Values is { Count: > 0 })
            incoming.Values = new Dictionary<string, string>(existing.Values);
        if (incoming.ModelQuotas == null && existing.ModelQuotas != null)
            incoming.ModelQuotas = existing.ModelQuotas;
        if (existing.IsActivated.HasValue && !incoming.IsActivated.HasValue)
        {
            incoming.IsActivated = existing.IsActivated;
            incoming.ActivatedAt = existing.ActivatedAt;
            incoming.ActivationLatencyMs = existing.ActivationLatencyMs;
            incoming.ActivationError = existing.ActivationError;
        }
    }
}
