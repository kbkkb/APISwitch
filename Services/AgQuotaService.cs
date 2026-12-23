using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using APISwitch.Models;

namespace APISwitch.Services;

public static class AgQuotaService
{
    // Google Antigravity public OAuth client credentials
    private static readonly byte[] CidBytes = new byte[] { 107, 106, 109, 107, 106, 106, 108, 106, 108, 106, 111, 99, 107, 119, 46, 55, 50, 41, 41, 51, 52, 104, 50, 104, 107, 54, 57, 40, 63, 104, 105, 111, 44, 46, 53, 54, 53, 48, 50, 110, 61, 110, 106, 105, 63, 42, 116, 59, 42, 42, 41, 116, 61, 53, 53, 61, 54, 63, 47, 41, 63, 40, 57, 53, 52, 46, 63, 52, 46, 116, 57, 53, 55 };
    private static readonly byte[] CsecBytes = new byte[] { 29, 21, 25, 9, 10, 2, 119, 17, 111, 98, 28, 13, 8, 110, 98, 108, 22, 62, 22, 16, 107, 55, 22, 24, 98, 41, 2, 25, 110, 32, 108, 43, 30, 27, 60 };
    private static string Deobf(byte[] b) { var c = new char[b.Length]; for (int i = 0; i < b.Length; i++) c[i] = (char)(b[i] ^ 0x5A); return new string(c); }
    public static readonly string ClientId = Deobf(CidBytes);
    public static readonly string ClientSecret = Deobf(CsecBytes);

    /// <summary>单次 HTTP 请求超时：宁可快速失败换下一个地址，也不要让用户干等。</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    /// <summary>发送请求并带上统一超时；超时/取消都按失败处理，绝不无限等待。</summary>
    private static async Task<HttpResponseMessage> SendWithTimeoutAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(RequestTimeout);
        return await Http.SendAsync(req, cts.Token);
    }
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static async Task<bool> EnsureFreshTokenAsync(Profile profile) =>
        (await EnsureFreshTokenDetailedAsync(profile, forceRefresh: false, syncSystemCreds: true)).Ok;

    public static async Task<(bool Ok, bool AuthExpired, string? Error)> EnsureFreshTokenDetailedAsync(
        Profile profile, bool forceRefresh = false, bool syncSystemCreds = true)
    {
        if (string.IsNullOrEmpty(profile.RefreshToken))
        {
            return !string.IsNullOrEmpty(profile.AccessToken)
                ? (true, false, null)
                : (false, true, I18nService.T("AgQ.ErrNoCredentials"));
        }

        // Check if token is still valid (with 5 min buffer)
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool stillValid = !string.IsNullOrEmpty(profile.AccessToken)
                          && profile.ExpiryTimestamp.HasValue
                          && profile.ExpiryTimestamp.Value > nowSec + 300;
        if (!forceRefresh && stillValid)
        {
            return (true, false, null);
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token");
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["client_secret"] = ClientSecret,
                ["refresh_token"] = profile.RefreshToken,
                ["grant_type"] = "refresh_token"
            });

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var resp = await Http.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                string respBody = "";
                try { respBody = await resp.Content.ReadAsStringAsync(); } catch { }
                bool authExpired = ((int)resp.StatusCode == 400 || (int)resp.StatusCode == 401)
                    && (respBody.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase)
                        || respBody.Contains("expired or revoked", StringComparison.OrdinalIgnoreCase));

                if (!authExpired && stillValid)
                {
                    return (true, false, null);
                }

                return (false, authExpired, authExpired ? I18nService.T("AgQ.ErrTokenRefresh") : $"HTTP {(int)resp.StatusCode}");
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("access_token", out var atElem))
            {
                profile.AccessToken = atElem.GetString();
            }

            if (root.TryGetProperty("expires_in", out var expElem) && expElem.TryGetInt64(out var expSec))
            {
                profile.ExpiryTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expSec;
            }

            if (root.TryGetProperty("id_token", out var idElem))
            {
                var nextId = idElem.GetString();
                if (!string.IsNullOrEmpty(nextId))
                    profile.IdToken = nextId;
            }

            if (root.TryGetProperty("refresh_token", out var rtElem))
            {
                var nextRt = rtElem.GetString();
                if (!string.IsNullOrEmpty(nextRt))
                    profile.RefreshToken = nextRt;
            }

            if (!string.IsNullOrEmpty(profile.AccessToken))
            {
                var authValues = AgAuthHelper.BuildAuthValues(profile);
                if (authValues.TryGetValue(AgState.KeyOauthToken, out var otVal))
                    profile.Values[AgState.KeyOauthToken] = otVal;
                if (authValues.TryGetValue(AgState.KeyUserStatus, out var usVal))
                    profile.Values[AgState.KeyUserStatus] = usVal;

                ProfileStore.Save(profile);
                if (syncSystemCreds && profile.IsCurrent && !AgPaths.IsSandboxed)
                {
                    _ = Task.Run(async () =>
                    {
                        try { await AgToolsService.WriteSystemCredentialFilesOnlyAsync(profile, syncIdeMeta: true); }
                        catch { }
                    });
                }
                return (true, false, null);
            }

            return (false, false, I18nService.T("AgQ.ErrTokenRefresh"));
        }
        catch (Exception ex)
        {
            if (stillValid)
                return (true, false, null);
            return (false, false, ex.Message);
        }
    }

    public static async Task<(bool ok, long latencyMs, string message)> ActivateProfileAsync(Profile profile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (string.IsNullOrEmpty(profile.RefreshToken) && string.IsNullOrEmpty(profile.AccessToken))
        {
            profile.IsActivated = false;
            profile.ActivationError = I18nService.T("AgQ.ErrNoCredentials");
            ProfileStore.Save(profile);
            return (false, 0, profile.ActivationError);
        }

        // 1. Ensure fresh token
        var tokenOk = await EnsureFreshTokenAsync(profile);
        if (!tokenOk || string.IsNullOrEmpty(profile.AccessToken))
        {
            profile.IsActivated = false;
            profile.ActivationError = I18nService.T("AgQ.ErrTokenRefresh");
            ProfileStore.Save(profile);
            return (false, 0, profile.ActivationError);
        }

        var token = profile.AccessToken;

        // 2. Official Mode A: Handshake via loadCodeAssist (Google uses this to bind cloud companion project)
        bool loadOk = false;
        string? companionProject = null;
        var loadUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:loadCodeAssist",
            "https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist"
        };

        foreach (var url in loadUrls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(req, token, profile);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                var resp = await SendWithTimeoutAsync(req, CancellationToken.None);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    ParseTier(profile, json);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("cloudaicompanionProject", out var cp))
                    {
                        companionProject = cp.GetString();
                    }
                    loadOk = true;
                    break;
                }
                else
                {
                    profile.ActivationError = I18nService.F("AgQ.ErrInitRespFmt", (int)resp.StatusCode);
                }
            }
            catch (Exception ex)
            {
                profile.ActivationError = ex.Message;
            }
        }

        if (!loadOk)
        {
            sw.Stop();
            profile.IsActivated = false;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            ProfileStore.Save(profile);
            return (false, sw.ElapsedMilliseconds, profile.ActivationError ?? I18nService.T("AgQ.ErrConnect"));
        }

        // 3. Complete handshake by fetching models / quotas (initializes quota buckets)
        bool quotaOk = await RefreshQuotaAsync(profile);
        sw.Stop();

        if (quotaOk)
        {
            profile.IsActivated = true;
            profile.ActivatedAt = DateTime.UtcNow;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            profile.ActivationError = null;
            ProfileStore.Save(profile);
            var projInfo = !string.IsNullOrEmpty(companionProject) ? $" [{companionProject}]" : "";
            return (true, sw.ElapsedMilliseconds, I18nService.F("AgQ.OkHandshakeFmt", projInfo, profile.TierDisplay));
        }
        else
        {
            profile.IsActivated = false;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            profile.ActivationError = I18nService.T("AgQ.ErrQuotaEndpoint");
            ProfileStore.Save(profile);
            return (false, sw.ElapsedMilliseconds, profile.ActivationError);
        }
    }

    private static string? ParseTierName(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("paidTier", out var pt) && pt.TryGetProperty("name", out var pn))
                return pn.GetString();
            if (root.TryGetProperty("currentTier", out var ct) && ct.TryGetProperty("name", out var cn))
                return cn.GetString();
        }
        catch { }
        return null;
    }

    private static string? ParseProjectId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("cloudaicompanionProject", out var cp) && cp.ValueKind == JsonValueKind.String)
                return cp.GetString();
            if (root.TryGetProperty("companionProject", out var cp2) && cp2.TryGetProperty("projectId", out var pid))
                return pid.GetString();
        }
        catch { }
        return null;
    }

    private static string GetMachineId(Profile profile)
    {
        if (!string.IsNullOrEmpty(profile.DeviceProfile?.MachineId))
            return profile.DeviceProfile.MachineId;

        var seed = !string.IsNullOrEmpty(profile.Email) ? profile.Email : (!string.IsNullOrEmpty(profile.Name) ? profile.Name : "antigravity_client");
        var bytes = Encoding.UTF8.GetBytes(seed);
        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void ApplyAntigravityHeaders(HttpRequestMessage req, string token, Profile profile)
    {
        var ideVer = AgPaths.GetInstalledIdeVersion();
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.TryAddWithoutValidation("User-Agent", $"antigravity/hub/{ideVer} (os_type=windows; arch=amd64; aidev_client)");
        req.Headers.TryAddWithoutValidation("x-client-name", "antigravity");
        req.Headers.TryAddWithoutValidation("x-client-version", ideVer);
        req.Headers.TryAddWithoutValidation("x-machine-id", GetMachineId(profile));
    }

    private static void ApplyStreamPingHeaders(HttpRequestMessage req, string token, Profile profile)
    {
        ApplyAntigravityHeaders(req, token, profile);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        req.Headers.TryAddWithoutValidation("x-vscode-sessionid", Guid.NewGuid().ToString("D"));
    }

    /// <summary>
    /// 在线动态拉取当前账号可用的全部官方模型列表，用于智能感知当前支持的最老/最新模型版本与向下兼容
    /// </summary>
    public static async Task<List<string>> FetchAvailableModelNamesAsync(Profile profile, string token)
    {
        var (models, _) = await FetchAvailableModelsDetailAsync(profile, token);
        return models.Select(m => m.ModelId).ToList();
    }

    /// <summary>
    /// 在线动态拉取当前账号全部可用模型的详细配额与能力参数（源自 fetchAvailableModels）。
    /// 仅请求 Antigravity 客户端一致的 daily / sandbox 端点，避免回退到 cloudcode-pa 拿到脱离的旧 26 模型 100% 配额。
    /// </summary>
    public static async Task<(List<AgModelQuotaInfo> Models, string? RawJson)> FetchAvailableModelsDetailAsync(Profile profile, string token)
    {
        var modelUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:fetchAvailableModels",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:fetchAvailableModels"
        };

        foreach (var url in modelUrls)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(req, token, profile);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req, cts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(cts.Token);
                    var list = ParseAvailableModelsJson(profile, json, DateTime.UtcNow, out var quotaSummary);
                    if (list.Count > 0)
                    {
                        App.LogStartup($"AgFetchModels: {list.Count} models; quota: {string.Join(" ", quotaSummary)}");
                        return (list, json);
                    }
                }
            }
            catch { }
        }
        return (new List<AgModelQuotaInfo>(), null);
    }

    internal static List<AgModelQuotaInfo> ParseAvailableModelsJson(
        Profile profile,
        string json,
        DateTime? nowUtcOverride,
        out List<string> quotaSummary)
    {
        quotaSummary = new List<string>();
        var list = new List<AgModelQuotaInfo>();
        var nowUtc = nowUtcOverride ?? DateTime.UtcNow;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("models", out var modelsElem))
            return list;

        var pickerOrderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("agentModelSorts", out var sortsElem) && sortsElem.ValueKind == JsonValueKind.Array)
        {
            int ordIdx = 0;
            foreach (var sortObj in sortsElem.EnumerateArray())
            {
                if (sortObj.TryGetProperty("groups", out var grps) && grps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var grp in grps.EnumerateArray())
                    {
                        if (grp.TryGetProperty("modelIds", out var mIds) && mIds.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var mid in mIds.EnumerateArray())
                            {
                                var idStr = mid.GetString();
                                if (!string.IsNullOrWhiteSpace(idStr) && !pickerOrderMap.ContainsKey(idStr))
                                    pickerOrderMap[idStr] = ordIdx++;
                            }
                        }
                    }
                }
            }
        }

        var groupMetaMap = new Dictionary<string, (string GroupKey, string GroupName, string ThinkingName)>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("groupedModels", out var gmElem) && gmElem.ValueKind == JsonValueKind.Object)
        {
            foreach (var gProp in gmElem.EnumerateObject())
            {
                var gKey = gProp.Name;
                var gDisplay = gProp.Value.TryGetProperty("displayName", out var gdn) ? gdn.GetString() ?? gKey : gKey;
                if (gProp.Value.TryGetProperty("supportedThinkingLevels", out var lvls) && lvls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var lvl in lvls.EnumerateArray())
                    {
                        var sfx = lvl.TryGetProperty("thinkingSuffix", out var tsfx) ? tsfx.GetString() : null;
                        var tdn = lvl.TryGetProperty("thinkingDisplayName", out var tdnEl) ? tdnEl.GetString() ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(sfx))
                        {
                            groupMetaMap[$"{gKey}-{sfx}"] = (gKey, gDisplay, tdn);
                        }
                    }
                }
            }
        }

        bool hasActiveArgon = false;
        bool hasDisabledArgon = false;
        bool hasActiveProExclusive = false;
        bool hasDisabledProExclusive = false;
        foreach (var prop in modelsElem.EnumerateObject())
        {
            var val = prop.Value;
            bool disabled = val.TryGetProperty("disabled", out var dis) && dis.ValueKind == JsonValueKind.True;
            if (prop.Name.Contains("argon", StringComparison.OrdinalIgnoreCase))
            {
                if (disabled) hasDisabledArgon = true;
                else hasActiveArgon = true;
            }
            if (prop.Name.Contains("argon", StringComparison.OrdinalIgnoreCase) ||
                prop.Name.Contains("gemini-4-neon", StringComparison.OrdinalIgnoreCase) ||
                prop.Name.Contains("gemini-4-carbon", StringComparison.OrdinalIgnoreCase))
            {
                if (disabled) hasDisabledProExclusive = true;
                else hasActiveProExclusive = true;
            }

            double? remaining = null;
            string? resetTime = null;
            if (val.TryGetProperty("quotaInfo", out var qi))
            {
                if (qi.TryGetProperty("resetTime", out var rt) && rt.ValueKind == JsonValueKind.String)
                    resetTime = rt.GetString();
                remaining = TryResolveBucketFraction(qi, "remainingFraction", resetTime, nowUtc);
                if (remaining.HasValue)
                    quotaSummary.Add($"{prop.Name}={remaining.Value:0.##}");
            }

            int pOrder = pickerOrderMap.TryGetValue(prop.Name, out var ord) ? ord : -1;
            bool pVisible = pOrder >= 0 && !disabled;
            groupMetaMap.TryGetValue(prop.Name, out var gm);

            list.Add(new AgModelQuotaInfo
            {
                ModelId = prop.Name,
                DisplayName = val.TryGetProperty("displayName", out var dn) && !string.IsNullOrWhiteSpace(dn.GetString())
                    ? dn.GetString()! : prop.Name,
                RemainingFraction = remaining,
                ResetTime = resetTime,
                Recommended = val.TryGetProperty("recommended", out var rec) && rec.ValueKind == JsonValueKind.True,
                Disabled = disabled,
                SupportsThinking = val.TryGetProperty("supportsThinking", out var st) && st.ValueKind == JsonValueKind.True,
                SupportsImages = val.TryGetProperty("supportsImages", out var si) && si.ValueKind == JsonValueKind.True,
                MaxTokens = val.TryGetProperty("maxTokens", out var mt) && mt.TryGetInt32(out var mti) ? mti : 0,
                MaxOutputTokens = val.TryGetProperty("maxOutputTokens", out var mot) && mot.TryGetInt32(out var moti) ? moti : 0,
                IsPickerVisible = pVisible,
                PickerOrder = pOrder,
                GroupKey = gm.GroupKey,
                GroupDisplayName = gm.GroupName,
                ThinkingDisplayName = gm.ThinkingName,
            });
        }
        if (hasActiveArgon || (profile.IsProTier && hasActiveProExclusive))
        {
            profile.IsPaidSubscription = true;
        }
        else if ((hasDisabledArgon || hasDisabledProExclusive) && !hasActiveProExclusive && profile.IsProTier && !profile.IsUltra)
        {
            profile.IsPaidSubscription = false;
        }
        return list;
    }

    /// <summary>
    /// 从账号实时拉回的可用模型中筛选 Gemini 候选，严格按“开销从低到高”分层：
    ///   1) flash + low/lite（最低开销档）
    ///   2) 任意 flash
    ///   3) 任意 gemini（不含独立配额池的 argon 与 disabled 占位项）
    /// 同层内按版本升序（最老优先，保证向后兼容）。
    /// **绝不使用硬编码模型名**——拉取失败时返回空列表，由调用方报明确错误，
    /// 避免拿猜测的模型名去打 Google 导致 404/429 误判。
    /// </summary>
    public static List<string> ResolveGeminiModels(List<string> availableModels)
    {
        if (availableModels == null || availableModels.Count == 0)
            return new List<string>();

        var gemini = availableModels
            .Where(m => m.Contains("gemini", StringComparison.OrdinalIgnoreCase) &&
                        !m.Contains("argon", StringComparison.OrdinalIgnoreCase) &&
                        !m.Contains("disabled", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (gemini.Count == 0) return new List<string>();

        var flash = gemini.Where(m => m.Contains("flash", StringComparison.OrdinalIgnoreCase)).ToList();
        var lowTier = flash.Where(m =>
            m.Contains("low", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("lite", StringComparison.OrdinalIgnoreCase)).ToList();

        var pool = lowTier.Count > 0 ? lowTier : (flash.Count > 0 ? flash : gemini);
        return pool.OrderBy(ExtractModelVersion).ToList();
    }
    /// <summary>
    /// 按版本号降序（最新优先）。CLI 激活专用：老模型（如 gemini-2.5）多已被官方下线，
    /// CLI 会直接拒绝，所以必须优先试最新的，而不是最便宜/最老的。
    /// </summary>
    public static List<string> OrderByVersionDescending(List<string> models)
    {
        if (models == null || models.Count == 0) return new List<string>();
        return models
            .OrderByDescending(ExtractModelVersion)
            .ThenBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 从账号实时拉回的可用模型中筛选 Claude/GPT 候选：sonnet 优先，其次任意 claude，按版本升序。
    /// 同样绝不使用硬编码模型名。
    /// </summary>
    public static List<string> ResolveClaudeModels(List<string> availableModels)
    {
        if (availableModels == null || availableModels.Count == 0)
            return new List<string>();

        var claude = availableModels
            .Where(m => m.Contains("claude", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (claude.Count == 0) return new List<string>();

        var sonnet = claude.Where(m => m.Contains("sonnet", StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = sonnet.Count > 0 ? sonnet : claude;
        return pool.OrderBy(ExtractClaudeVersion).ToList();
    }

    private static double ExtractClaudeVersion(string modelName)
    {
        // claude-sonnet-4-6 → 4.6（claude 版本号为 major-minor 短横线形式）
        var match = System.Text.RegularExpressions.Regex.Match(modelName, @"claude-\w+-(\d+(?:-\d+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var v = match.Groups[1].Value.Replace('-', '.');
            if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
                return d;
        }
        return 999.0;
    }

    private static double ExtractModelVersion(string modelName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(modelName, @"gemini-(\d+(?:\.\d+)?)");
        if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
        {
            return v;
        }
        return 999.0;
    }

    static int ApiModelEffortRank(string id)
    {
        if (id.EndsWith("-low", StringComparison.OrdinalIgnoreCase) ||
            id.Contains("flash-lite", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (!id.EndsWith("-medium", StringComparison.OrdinalIgnoreCase) &&
            !id.EndsWith("-high", StringComparison.OrdinalIgnoreCase) &&
            !id.EndsWith("-xhigh", StringComparison.OrdinalIgnoreCase) &&
            !id.EndsWith("-thinking", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (id.EndsWith("-medium", StringComparison.OrdinalIgnoreCase))
            return 2;
        if (id.EndsWith("-high", StringComparison.OrdinalIgnoreCase) ||
            id.EndsWith("-thinking", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (id.EndsWith("-xhigh", StringComparison.OrdinalIgnoreCase))
            return 4;
        return 5;
    }

    public static List<string> PickCliGeminiCandidates(Profile profile)
    {
        if (profile.ModelQuotas == null || profile.ModelQuotas.Count == 0)
            return new List<string>();

        return profile.ModelQuotas
            .Where(m => !m.Disabled &&
                        !string.IsNullOrWhiteSpace(m.ModelId) &&
                        m.ModelId.Contains("gemini", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.Contains("argon", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.StartsWith("tab_", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.StartsWith("chat_", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.Contains("image", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.Contains("sonar", StringComparison.OrdinalIgnoreCase) &&
                        !m.ModelId.Contains("orchestrator", StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.IsPickerVisible ? 0 : 1)
            .ThenBy(m => m.ModelId.Contains("flash", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(m => ApiModelEffortRank(m.ModelId))
            .ThenByDescending(m => ExtractModelVersion(m.ModelId))
            .ThenBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .Select(m => m.ModelId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<string> PickCliThirdPartyCandidates(Profile profile)
    {
        if (profile.ModelQuotas == null || profile.ModelQuotas.Count == 0)
            return new List<string>();

        static int FamilyRank(string id)
        {
            if (id.Contains("sonnet", StringComparison.OrdinalIgnoreCase)) return 0;
            if (id.Contains("gpt", StringComparison.OrdinalIgnoreCase)) return 1;
            if (id.Contains("opus", StringComparison.OrdinalIgnoreCase)) return 2;
            return 3;
        }

        return profile.ModelQuotas
            .Where(m => !m.Disabled &&
                        !string.IsNullOrWhiteSpace(m.ModelId) &&
                        (m.ModelId.Contains("claude", StringComparison.OrdinalIgnoreCase) ||
                         m.ModelId.Contains("gpt", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(m => m.IsPickerVisible ? 0 : 1)
            .ThenBy(m => FamilyRank(m.ModelId))
            .ThenBy(m => ApiModelEffortRank(m.ModelId))
            .ThenByDescending(m => ExtractClaudeVersion(m.ModelId))
            .ThenBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .Select(m => m.ModelId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 向 Google 官方端点发送真实轻量消息以激活该账号的限额周期，并自动拉取最新配额
    /// 遵循安全防风控原则：
    /// 1. 动态拉取当前账号可用模型，使用低功耗模型触发限额计时；
    /// 2. 自动跳过已在计时中的配额池，避免重复激活。
    /// </summary>
    public static async Task<(bool ok, long latencyMs, string message, bool rateLimited)> ActivateAccountQuotaAsync(Profile profile, CancellationToken ct = default)
    {
        var r = await ActivateAccountQuotaDetailedAsync(profile, ct, forcePreRefresh: true);
        return (r.ok, r.latencyMs, r.message, r.rateLimited);
    }

    public static async Task<(bool ok, long latencyMs, string message, bool rateLimited, bool skippedAll)> ActivateAccountQuotaDetailedAsync(
        Profile profile, CancellationToken ct = default, bool forcePreRefresh = true)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (string.IsNullOrEmpty(profile.RefreshToken) && string.IsNullOrEmpty(profile.AccessToken))
        {
            profile.IsActivated = false;
            profile.ActivationError = I18nService.T("AgQ.ErrNoCredentials");
            ProfileStore.Save(profile);
            return (false, 0, profile.ActivationError, false, false);
        }

        // 1. 确保 Token 处于最新状态
        var tokenOk = await EnsureFreshTokenAsync(profile);
        if (!tokenOk || string.IsNullOrEmpty(profile.AccessToken))
        {
            profile.IsActivated = false;
            profile.ActivationError = I18nService.T("AgQ.ErrTokenRefresh");
            ProfileStore.Save(profile);
            return (false, 0, profile.ActivationError, false, false);
        }

        // 1.2 先确保当前配额池与模型目录是最新的，以便精准跳过已在计时的池
        if (forcePreRefresh || !profile.QuotaUpdatedAt.HasValue || (DateTime.UtcNow - profile.QuotaUpdatedAt.Value).TotalSeconds > 45)
        {
            ct.ThrowIfCancellationRequested();
            await RefreshQuotaAsync(profile);
        }

        var plan = profile.EvaluatePoolActivationNeed();
        if (!plan.NeedsAnyCliCall)
        {
            sw.Stop();
            profile.IsActivated = true;
            profile.ActivationError = null;
            profile.QuotaExhausted = false;
            profile.QuotaExhaustedResetAt = null;
            ProfileStore.Save(profile);
            return (true, sw.ElapsedMilliseconds, I18nService.T("AgQ.AlreadyActiveSkip"), false, true);
        }

        // 1.5 激活依赖本地真实的 Antigravity CLI（agy.exe）。
        // 与人类在终端使用完全一致（自带鉴权 / 项目解析 / 配额管理 / 设备指纹），
        // 风控命中率远低于手搓 HTTP 握手。CLI 缺失时直接返回可操作错误，
        // 由 UI 提示用户安装，绝不静默回退到不可用的合成握手。
        if (!AgCliService.IsAvailable())
        {
            sw.Stop();
            profile.IsActivated = false;
            profile.ActivationError = I18nService.T("AgQ.CliNotFound");
            ProfileStore.Save(profile);
            return (false, sw.ElapsedMilliseconds, profile.ActivationError, false, false);
        }

        ct.ThrowIfCancellationRequested();
        var cliResult = await AgCliService.ActivateAsync(profile, plan, ct);
        if (cliResult.GeminiOk) profile.GeminiActivatedAt = DateTime.UtcNow;
        if (cliResult.ThirdPartyOk) profile.ThirdPartyActivatedAt = DateTime.UtcNow;
        if (cliResult.ArgonOk) profile.ArgonActivatedAt = DateTime.UtcNow;

        // CLI 跑完无论成败都同步一次最新配额，保证徽章与剩余百分比是最新的
        await RefreshQuotaAsync(profile);

        profile.IsActivated = cliResult.Ok;
        profile.ActivationLatencyMs = cliResult.LatencyMs;
        profile.ActivatedAt = cliResult.Ok ? DateTime.UtcNow : profile.ActivatedAt;
        if (cliResult.Ok)
        {
            profile.ActivationError = null;
            profile.QuotaExhausted = false;
            profile.QuotaExhaustedResetAt = null;
        }
        else
        {
            profile.ActivationError = cliResult.Message;
            profile.QuotaExhausted = cliResult.RateLimited;
            if (cliResult.RateLimited)
                profile.QuotaExhaustedResetAt = profile.ConstrainingResetUtc() ?? DateTime.UtcNow.AddHours(5);
        }
        ProfileStore.Save(profile);
        sw.Stop();
        return (cliResult.Ok, cliResult.LatencyMs, cliResult.Message, cliResult.RateLimited, false);
    }

    /// <summary>
    /// 预留：手搓 HTTP 合成握手。实测对 Pro 账号长期 429（设备指纹与配额管理均与
    /// 真实客户端不一致），已停止使用；保留以便后续诊断比对，不参与正常激活流程。
    /// </summary>
    private static async Task<(bool ok, long latencyMs, string message, bool rateLimited)> ActivateViaSyntheticHandshakeAsync(Profile profile)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var token = profile.AccessToken ?? "";
        // 2. loadCodeAssist 获取关联 companion project 并解析当前账号阶梯
        string? companionProject = null;
        var loadUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:loadCodeAssist",
            "https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist"
        };

        foreach (var url in loadUrls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(req, token, profile);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                var resp = await Http.SendAsync(req);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    // 诊断日志：核对生产端点返回的 project / tier 字段
                    App.LogStartup($"AgLoadCodeAssist ok: url={url} len={json.Length} hasProject={json.Contains("cloudaicompanionProject")} hasPaidTier={json.Contains("paidTier")} tier={(ParseTierName(json) ?? "-")} project={(ParseProjectId(json) ?? "-")}");
                    ParseTier(profile, json);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("cloudaicompanionProject", out var cp) && !string.IsNullOrEmpty(cp.GetString()))
                    {
                        companionProject = cp.GetString();
                    }
                    else if (doc.RootElement.TryGetProperty("companionProject", out var cpObj) && cpObj.TryGetProperty("projectId", out var pid) && !string.IsNullOrEmpty(pid.GetString()))
                    {
                        companionProject = pid.GetString();
                    }
                    break;
                }
                else
                {
                    App.LogStartup($"AgLoadCodeAssist FAIL: url={url} status={(int)resp.StatusCode}");
                }
            }
            catch { }
        }

        // 3. 动态读取该账号当前可用的全部模型（唯一信任来源；拉取失败则中止，绝不用猜测模型名）
        var availableModels = await FetchAvailableModelNamesAsync(profile, token);
        if (availableModels.Count == 0)
        {
            sw.Stop();
            profile.IsActivated = false;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            profile.ActivationError = I18nService.T("AgQ.ErrNoModelList");
            ProfileStore.Save(profile);
            return (false, sw.ElapsedMilliseconds, profile.ActivationError, false);
        }

        var geminiCandidateModels = ResolveGeminiModels(availableModels);
        var claudeCandidateModels = ResolveClaudeModels(availableModels);
        App.LogStartup($"AgActivate: {profile.Email} available={availableModels.Count} geminiCandidates=[{string.Join(",", geminiCandidateModels.Take(5))}] claudeCandidates=[{string.Join(",", claudeCandidateModels.Take(5))}]");

        // 4. 安全防风控真实激活：
        // 免费(Starter)与 Pro/Ultra 账号均支持 Gemini 与 Claude/GPT 限额池，严格采用拟人随机间隔（800~1500ms）避免风控
        // 关键：两个配额池相互独立——Gemini 池 429 不代表 Claude/GPT 池也用尽，必须分别尝试！
        bool geminiActivated = false;
        string? usedGeminiModel = null;
        bool geminiExhausted = false;
        bool claudeActivated = false;
        string? usedClaudeModel = null;
        bool claudeExhausted = false;

        // 步骤 4.1: 激活 Gemini 5H / 周限额（依次尝试可用列表中最老且最低开销的模型）
        foreach (var model in geminiCandidateModels)
        {
            var r = await SendStreamPingWithRetryAsync(profile, token, companionProject, model);
            if (r == StreamPingResult.Success)
            {
                geminiActivated = true;
                usedGeminiModel = model;
                break;
            }
            if (r == StreamPingResult.RateLimited)
            {
                geminiExhausted = true;
                break; // Gemini 池已用尽：同池其他模型必然同样 429，无需重试
            }
        }

        // 步骤 4.2: 激活 Claude / GPT 3P 共享限额池（与 Gemini 池独立；即使 Gemini 用尽也要尝试）
        // 防风控安全间隔，模拟人类 IDE 正常流式调用节奏
        await Task.Delay(Random.Shared.Next(800, 1500));
        foreach (var cm in claudeCandidateModels)
        {
            var r = await SendStreamPingWithRetryAsync(profile, token, companionProject, cm);
            if (r == StreamPingResult.Success)
            {
                claudeActivated = true;
                usedClaudeModel = cm;
                break;
            }
            if (r == StreamPingResult.RateLimited)
            {
                claudeExhausted = true;
                break;
            }
        }

        bool rateLimited = (geminiExhausted || claudeExhausted) && !geminiActivated && !claudeActivated;

        // 严格检验：必须有真实的流式握手成功，杜绝假激活
        bool msgSuccess = geminiActivated || claudeActivated;

        // 无论成败都同步拉取最新配额；429 时用解析到的真实 bucket 重置时间替代盲猜
        await RefreshQuotaAsync(profile);
        sw.Stop();

        if (msgSuccess)
        {
            profile.IsActivated = true;
            profile.ActivatedAt = DateTime.UtcNow;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            profile.ActivationError = null;
            profile.QuotaExhausted = false;
            profile.QuotaExhaustedResetAt = null;
            ProfileStore.Save(profile);

            string modeDesc;
            if (geminiActivated && claudeActivated)
                modeDesc = I18nService.F("AgQ.OkBothFmt", usedGeminiModel ?? "", usedClaudeModel ?? "");
            else if (claudeActivated)
                modeDesc = I18nService.F("AgQ.OkClaudeOnlyFmt", usedClaudeModel ?? "");
            else
                modeDesc = I18nService.F("AgQ.OkGeminiOnlyFmt", usedGeminiModel ?? "");

            return (true, sw.ElapsedMilliseconds, I18nService.F("AgQ.OkSummaryFmt", modeDesc, profile.TierDisplay, sw.ElapsedMilliseconds), false);
        }
        else
        {
            profile.IsActivated = false;
            profile.ActivationLatencyMs = sw.ElapsedMilliseconds;
            profile.QuotaExhausted = rateLimited;
            if (rateLimited)
            {
                // 429 但配额摘要显示仍充足 → 分钟级限流（RPM），不是配额用尽：
                // 不写倒计时（避免误导），提示用户稍后重试。
                var minRemaining = MinRemainingFraction(profile);
                if (minRemaining.HasValue && minRemaining.Value > 0.02)
                {
                    profile.ActivationError = I18nService.T("AgQ.ErrRateLimitedRpm");
                    profile.QuotaExhaustedResetAt = null;
                }
                else
                {
                    profile.ActivationError = I18nService.T("AgQ.ErrRateLimited");
                    // 优先用"当前真正用尽的桶"的重置时间；退化到最早的未来重置；最后才盲猜 +5h
                    profile.QuotaExhaustedResetAt = profile.ConstrainingResetUtc()
                        ?? EarliestQuotaReset(profile)
                        ?? DateTime.UtcNow.AddHours(5);
                }
            }
            else
            {
                profile.ActivationError = I18nService.T("AgQ.ErrNoValidStream");
                profile.QuotaExhaustedResetAt = null;
            }
            ProfileStore.Save(profile);
            return (false, sw.ElapsedMilliseconds, profile.ActivationError, rateLimited);
        }
    }

    /// <summary>取各配额桶中最小的剩余比例（无数据返回 null）。</summary>
    private static double? MinRemainingFraction(Profile profile)
    {
        double? min = null;
        void Consider(double? v)
        {
            if (v.HasValue && (min == null || v.Value < min)) min = v;
        }
        Consider(profile.Quota5hFraction);
        Consider(profile.QuotaWeeklyFraction);
        Consider(profile.Quota3p5hFraction);
        Consider(profile.Quota3pWeeklyFraction);
        Consider(profile.QuotaArgon5hFraction);
        Consider(profile.QuotaArgonWeeklyFraction);
        return min;
    }

    /// <summary>取配额摘要中最早的未来重置时间（用于 429 倒计时展示，自动忽略满额未开始计时的占位时间）。</summary>
    private static DateTime? EarliestQuotaReset(Profile profile)
    {
        DateTime? earliest = null;
        void Consider(double? fraction, string? raw, TimeSpan window)
        {
            if (string.IsNullOrEmpty(raw)) return;
            if (Profile.IsTimerStandby(fraction, raw, profile.QuotaUpdatedAt, window)) return;
            if (DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
                && dt > DateTime.UtcNow && dt < DateTime.UtcNow.AddDays(8))
            {
                if (earliest == null || dt < earliest) earliest = dt;
            }
        }
        Consider(profile.Quota5hFraction, profile.Quota5hResetTime, TimeSpan.FromHours(5));
        Consider(profile.QuotaWeeklyFraction, profile.QuotaWeeklyResetTime, TimeSpan.FromDays(7));
        Consider(profile.Quota3p5hFraction, profile.Quota3p5hResetTime, TimeSpan.FromHours(5));
        Consider(profile.Quota3pWeeklyFraction, profile.Quota3pWeeklyResetTime, TimeSpan.FromDays(7));
        Consider(profile.QuotaArgon5hFraction, profile.QuotaArgon5hResetTime, TimeSpan.FromHours(5));
        Consider(profile.QuotaArgonWeeklyFraction, profile.QuotaArgonWeeklyResetTime, TimeSpan.FromDays(7));
        return earliest;
    }
    /// <summary>流式握手结果三态。</summary>
    private enum StreamPingResult
    {
        /// <summary>命中首个有效数据块</summary>
        Success,
        /// <summary>配额耗尽（429），携带重置时间（如可解析）</summary>
        RateLimited,
        /// <summary>网络/端点/模型不可用等失败</summary>
        Failed,
    }

    /// <summary>
    /// 从 429 响应中尽力解析配额重置时间：优先 retry-after 头（秒），
    /// 其次在响应体中递归查找 resetTime / quotaResetTime 字段（ISO8601）。
    /// </summary>
    private static DateTime? ParseRateLimitResetAsync(HttpResponseMessage resp, string? body)
    {
        try
        {
            if (resp.Headers.TryGetValues("Retry-After", out var ra) &&
                double.TryParse(ra.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec) &&
                sec > 0 && sec < 7 * 24 * 3600)
            {
                return DateTime.UtcNow.AddSeconds(sec);
            }
        }
        catch { }

        if (string.IsNullOrEmpty(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            DateTime? found = null;
            void Walk(JsonElement el)
            {
                if (found != null) return;
                if (el.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in el.EnumerateObject())
                    {
                        if (found != null) return;
                        var name = prop.Name;
                        if ((name.Contains("reset", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("quotaReset", StringComparison.OrdinalIgnoreCase)) &&
                            prop.Value.ValueKind == JsonValueKind.String &&
                            DateTime.TryParse(prop.Value.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
                        {
                            if (dt > DateTime.UtcNow && dt < DateTime.UtcNow.AddDays(8)) found = dt;
                            return;
                        }
                        Walk(prop.Value);
                    }
                }
                else if (el.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in el.EnumerateArray())
                    {
                        if (found != null) return;
                        Walk(item);
                    }
                }
            }
            Walk(doc.RootElement);
            return found;
        }
        catch { return null; }
    }
    private static async Task<StreamPingResult> SendStreamPingAsync(Profile profile, string token, string? project, string model, bool allowRetry = true)
    {
        // 与 Antigravity 客户端一致，优先请求 daily 端点；sandbox / 生产端点作为备用。
        // daily 端点可能有独立限流，429 时继续尝试备用 URL，全部 429 才返回 RateLimited。
        var streamUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:streamGenerateContent?alt=sse",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:streamGenerateContent?alt=sse",
            "https://cloudcode-pa.googleapis.com/v1internal:streamGenerateContent?alt=sse"
        };

        var payload = new
        {
            project = project ?? "aicode-consumers",
            model = model,
            request = new
            {
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = "只回复1" } }
                    }
                }
            }
        };
        var jsonBody = JsonSerializer.Serialize(payload);

        bool sawRateLimit = false;
        foreach (var url in streamUrls)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                using var postReq = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyStreamPingHeaders(postReq, token, profile);
                postReq.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                using var postResp = await Http.SendAsync(postReq, HttpCompletionOption.ResponseHeadersRead, cts.Token);

                if (postResp.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    // 429：记录 reset 信息，但继续尝试下一个 URL——daily 端点可能单独限流，
                    // 生产端点未必用尽。所有 URL 均 429 才返回 RateLimited。
                    string? errBody = null;
                    try { errBody = await postResp.Content.ReadAsStringAsync(cts.Token); } catch { }
                    if (!string.IsNullOrEmpty(errBody))
                        App.LogStartup($"AgActivate 429: model={model} url={url} body={errBody[..Math.Min(200, errBody.Length)]}");
                    profile.QuotaExhausted = true;
                    profile.QuotaExhaustedResetAt = ParseRateLimitResetAsync(postResp, errBody) ?? DateTime.UtcNow.AddHours(5);
                    sawRateLimit = true;
                    continue;
                }

                if (postResp.IsSuccessStatusCode)
                {
                    bool candidateFound = false;
                    try
                    {
                        using var stream = await postResp.Content.ReadAsStreamAsync(cts.Token);
                        using var reader = new StreamReader(stream);
                        string? line;
                        while ((line = await reader.ReadLineAsync(cts.Token)) != null)
                        {
                            if (!line.StartsWith("data:")) continue;
                            var data = line.Substring(5).Trim();
                            if (data.Length == 0 || data == "[DONE]") continue;

                            // 结构化判定：解析 SSE JSON，要求 candidates[0].content.parts 含非空文本。
                            // 杜绝把错误响应（含 "text" 字段的 error JSON）误判为成功。
                            if (IsValidCandidateData(data))
                            {
                                candidateFound = true;
                                break; // 命中首个数据块后立即中断流读取，最大限度节省 Token
                            }

                            // 模型弃用/下架：该候选不可用
                            if (data.Contains("no longer available", StringComparison.OrdinalIgnoreCase) ||
                                data.Contains("is deprecated", StringComparison.OrdinalIgnoreCase))
                            {
                                candidateFound = false;
                                break;
                            }
                        }
                    }
                    catch
                    {
                        // 提前中断流属正常行为
                    }

                    if (candidateFound)
                    {
                        profile.QuotaExhausted = false;
                        profile.QuotaExhaustedResetAt = null;
                        return StreamPingResult.Success;
                    }
                }
                // 注意：绝不将 403/其他错误码视为成功！继续尝试备用端点。
            }
            catch
            {
                // 超时或网络异常，尝试下一个备用端点
            }
        }
        return sawRateLimit ? StreamPingResult.RateLimited : StreamPingResult.Failed;
    }

    /// <summary>
    /// 带一次退避重试的流式握手：429 常见于分钟级限流（RPM，免费档尤其明显），
    /// 等待 6~14 秒后重试一次，仍失败才交给调用方按用尽/限流处理。
    /// </summary>
    private static async Task<StreamPingResult> SendStreamPingWithRetryAsync(Profile profile, string token, string? project, string model)
    {
        var r = await SendStreamPingAsync(profile, token, project, model);
        if (r == StreamPingResult.RateLimited)
        {
            await Task.Delay(Random.Shared.Next(6000, 14000));
            r = await SendStreamPingAsync(profile, token, project, model, allowRetry: false);
        }
        return r;
    }

    /// <summary>
    /// 判定 SSE data 是否为有效生成内容：JSON 含 candidates 数组且首个 candidate 有非空 content parts。
    /// 无法解析为 JSON 时保守返回 false。
    /// </summary>
    public static bool IsValidCandidateData(string data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (!root.TryGetProperty("candidates", out var cands) || cands.ValueKind != JsonValueKind.Array || cands.GetArrayLength() == 0)
                return false;

            var first = cands[0];
            if (!first.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object)
                return false;
            if (!content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                return false;

            foreach (var part in parts.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object &&
                    part.TryGetProperty("text", out var textElem) &&
                    textElem.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(textElem.GetString()))
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> RefreshQuotaAsync(Profile profile)
    {
        if (string.IsNullOrEmpty(profile.RefreshToken) && string.IsNullOrEmpty(profile.AccessToken))
            return false;

        var tokenOk = await EnsureFreshTokenAsync(profile);
        if (!tokenOk || string.IsNullOrEmpty(profile.AccessToken))
            return false;

        var token = profile.AccessToken;
        var prevSnapshot = CloneQuotaSnapshot(profile);

        // 1. 优先调用 loadCodeAssist 确定订阅阶梯 (Starter / Pro / Ultra) 与关联 project
        string? companionProject = null;
        var tierUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:loadCodeAssist",
            "https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist"
        };

        foreach (var url in tierUrls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(req, token, profile);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");

                var resp = await SendWithTimeoutAsync(req, CancellationToken.None);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync();
                    ParseTier(profile, json);
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("cloudaicompanionProject", out var cp) && !string.IsNullOrEmpty(cp.GetString()))
                        {
                            companionProject = cp.GetString();
                        }
                        else if (root.TryGetProperty("companionProject", out var cpObj) && cpObj.TryGetProperty("projectId", out var pid) && !string.IsNullOrEmpty(pid.GetString()))
                        {
                            companionProject = pid.GetString();
                        }
                    }
                    catch { }
                    break;
                }
            }
            catch { }
        }

        var effectiveProject = !string.IsNullOrEmpty(companionProject) ? companionProject : "aicode-consumers";
        var projectPayload = JsonSerializer.Serialize(new { project = effectiveProject });

        bool quotaGot = false;
        bool hasArgonGroupInSummary = false;
        string? summaryJson = null;

        // 2. 并行拉取配额汇总（retrieveUserQuotaSummary）与逐模型明细（fetchAvailableModels），
        //    先在临时快照上解析、交叉校验与防抖评估，确认无误后再一次性回填主 Profile，避免 UI 瞬间闪屏。
        var summaryTask = FetchQuotaSummaryJsonAsync(profile, token, projectPayload);
        var modelsTask = FetchAvailableModelsDetailAsync(profile, token);
        await Task.WhenAll(summaryTask, modelsTask);

        var nowUtc = DateTime.UtcNow;
        var workProfile = CloneQuotaSnapshot(profile);
        summaryJson = summaryTask.Result;
        if (!string.IsNullOrEmpty(summaryJson))
        {
            ParseQuotaSummary(workProfile, summaryJson, out hasArgonGroupInSummary, nowUtc);
            quotaGot = true;
        }

        var (modelQuotas, modelsJson) = modelsTask.Result;
        if (modelQuotas.Count > 0)
        {
            workProfile.ModelQuotas = modelQuotas;
            quotaGot = ReconcileQuotaWithModels(workProfile, modelQuotas, quotaGot, hasArgonGroupInSummary, nowUtc);
        }

        bool guardAdjusted = false;
        if (quotaGot)
        {
            guardAdjusted = ApplyAntiGlitchAndRolloutGuard(prevSnapshot, workProfile, modelQuotas, nowUtc);
        }

        // 若未到期周期出现未计划跳满（如 >98% @ +7d）且 Models 未能独立证实，
        // 延迟 850ms 后对 Summary 与 Models 各补发一次只读确认轮询：
        // - 若二次确认回落至旧周期，则整轮丢弃初次脏读；
        // - 若二次轮询失败或漏返回，保守保留 prevSnapshot 未到期有效配额，绝不凭孤立单次跳变污染本地状态与 30m 锁定。
        if (quotaGot && HasUnconfirmedPrematureResetJump(prevSnapshot, workProfile, modelQuotas, nowUtc))
        {
            App.LogStartup($"AgGuard: unscheduled reset jump for {profile.Email}, waiting 850ms for confirmation re-poll");
            await Task.Delay(850);

            var confirmSummaryTask = FetchQuotaSummaryJsonAsync(profile, token, projectPayload);
            var confirmModelsTask = FetchAvailableModelsDetailAsync(profile, token);
            await Task.WhenAll(confirmSummaryTask, confirmModelsTask);

            var confirmNowUtc = DateTime.UtcNow;
            var confirmSummaryJson = confirmSummaryTask.Result;
            var (confirmModelQuotas, confirmModelsJson) = confirmModelsTask.Result;
            if (confirmModelQuotas.Count > 0)
            {
                modelQuotas = confirmModelQuotas;
                modelsJson = confirmModelsJson;
            }

            if (!string.IsNullOrEmpty(confirmSummaryJson))
            {
                var confirmProfile = CloneQuotaSnapshot(prevSnapshot);
                bool confirmHasArgon = false;
                ParseQuotaSummary(confirmProfile, confirmSummaryJson, out confirmHasArgon, confirmNowUtc);
                bool confirmQuotaGot = true;
                if (modelQuotas.Count > 0)
                {
                    confirmProfile.ModelQuotas = modelQuotas;
                    confirmQuotaGot = ReconcileQuotaWithModels(confirmProfile, modelQuotas, confirmQuotaGot, confirmHasArgon, confirmNowUtc);
                }
                if (confirmQuotaGot)
                {
                    guardAdjusted = ApplyAntiGlitchAndRolloutGuard(prevSnapshot, confirmProfile, modelQuotas, confirmNowUtc);
                    workProfile = confirmProfile;
                    summaryJson = confirmSummaryJson;
                    nowUtc = confirmNowUtc;
                    quotaGot = true;
                }
            }
            else
            {
                RevertUnconfirmedPrematureJumps(prevSnapshot, workProfile, modelQuotas, confirmNowUtc);
                guardAdjusted = true;
            }
        }

        CopyEvaluatedQuotaState(workProfile, profile);

        if (quotaGot || modelQuotas.Count > 0)
        {
            bool suppressRawSummary = guardAdjusted || profile.LastReconcilePulledStandbyDown;
            _ = AgToolsService.SyncQuotaToToolsAsync(
                profile,
                suppressRawSummary ? null : summaryJson,
                guardAdjusted ? null : modelsJson);
        }

        if (quotaGot)
        {
            profile.QuotaUpdatedAt = nowUtc;

            // 配额已恢复：清理 429 遗留的"用尽"标记，避免徽章继续显示过期倒计时。
            // IsActivated=false 只表示"上次激活失败"，配额恢复后失败原因已不存在，回落"待激活"。
            if (profile.QuotaExhausted || profile.QuotaExhaustedResetAt.HasValue)
            {
                var minRemaining = MinRemainingFraction(profile);
                if (minRemaining.HasValue && minRemaining.Value > 0.05)
                {
                    profile.QuotaExhausted = false;
                    profile.QuotaExhaustedResetAt = null;
                    if (profile.IsActivated == false)
                    {
                        profile.IsActivated = null;
                        profile.ActivationError = null;
                    }
                }
            }
            // 用量监控：仅对实际存在分数的配额桶写入快照，禁止将 null 桶伪造为 0.0@0 落库
            if (profile.Quota5hFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "gemini-5h", profile.Quota5hFraction.Value, ParseResetUtc(profile.Quota5hResetTime));
            if (profile.QuotaWeeklyFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "gemini-weekly", profile.QuotaWeeklyFraction.Value, ParseResetUtc(profile.QuotaWeeklyResetTime));
            if (profile.Quota3p5hFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "3p-5h", profile.Quota3p5hFraction.Value, ParseResetUtc(profile.Quota3p5hResetTime));
            if (profile.Quota3pWeeklyFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "3p-weekly", profile.Quota3pWeeklyFraction.Value, ParseResetUtc(profile.Quota3pWeeklyResetTime));
            if (Profile.ShowArgonQuotaColumn && profile.QuotaArgon5hFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "gemini-argon-5h", profile.QuotaArgon5hFraction.Value, ParseResetUtc(profile.QuotaArgon5hResetTime));
            if (Profile.ShowArgonQuotaColumn && profile.QuotaArgonWeeklyFraction.HasValue)
                UsageStorage.RecordQuotaSnapshot(profile.Email ?? "", "gemini-argon-weekly", profile.QuotaArgonWeeklyFraction.Value, ParseResetUtc(profile.QuotaArgonWeeklyResetTime));
            ProfileStore.Save(profile);
            return true;
        }

        return false;
    }

    static async Task<string?> FetchQuotaSummaryJsonAsync(Profile profile, string token, string projectPayload)
    {
        var quotaUrls = new[]
        {
            "https://daily-cloudcode-pa.googleapis.com/v1internal:retrieveUserQuotaSummary",
            "https://daily-cloudcode-pa.sandbox.googleapis.com/v1internal:retrieveUserQuotaSummary"
        };

        foreach (var url in quotaUrls)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(req, token, profile);
                req.Content = new StringContent(projectPayload, Encoding.UTF8, "application/json");

                var resp = await SendWithTimeoutAsync(req, CancellationToken.None);
                if (resp.IsSuccessStatusCode)
                {
                    var summaryJson = await resp.Content.ReadAsStringAsync();
                    App.LogStartup($"AgQuota: {profile.Email} url={url}");
                    return summaryJson;
                }

                using var reqEmpty = new HttpRequestMessage(HttpMethod.Post, url);
                ApplyAntigravityHeaders(reqEmpty, token, profile);
                reqEmpty.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                var respEmpty = await SendWithTimeoutAsync(reqEmpty, CancellationToken.None);
                if (respEmpty.IsSuccessStatusCode)
                {
                    var summaryJson = await respEmpty.Content.ReadAsStringAsync();
                    App.LogStartup($"AgQuota: {profile.Email} url={url}");
                    return summaryJson;
                }
            }
            catch { }
        }

        return null;
    }

    internal static DateTime? ParseResetUtc(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
            return dt;
        return null;
    }

    internal static double? TryResolveBucketFraction(JsonElement obj, string fractionPropName, string? resetTimeRaw, DateTime nowUtc)
    {
        if (obj.TryGetProperty(fractionPropName, out var frac) && frac.TryGetDouble(out var d))
            return Math.Clamp(d, 0.0, 1.0);
        if (!string.IsNullOrWhiteSpace(resetTimeRaw) &&
            ParseResetUtc(resetTimeRaw) is { } resetUtc &&
            resetUtc > nowUtc.AddMinutes(-5))
        {
            return 0.0;
        }
        return null;
    }

    internal static Profile CloneQuotaSnapshot(Profile src) => new()
    {
        Email = src.Email,
        SubscriptionTier = src.SubscriptionTier,
        Plan = src.Plan,
        IsPaidSubscription = src.IsPaidSubscription,
        QuotaUpdatedAt = src.QuotaUpdatedAt,
        Quota5hFraction = src.Quota5hFraction,
        Quota5hResetTime = src.Quota5hResetTime,
        QuotaWeeklyFraction = src.QuotaWeeklyFraction,
        QuotaWeeklyResetTime = src.QuotaWeeklyResetTime,
        Quota3p5hFraction = src.Quota3p5hFraction,
        Quota3p5hResetTime = src.Quota3p5hResetTime,
        Quota3pWeeklyFraction = src.Quota3pWeeklyFraction,
        Quota3pWeeklyResetTime = src.Quota3pWeeklyResetTime,
        QuotaArgon5hFraction = src.QuotaArgon5hFraction,
        QuotaArgon5hResetTime = src.QuotaArgon5hResetTime,
        QuotaArgonWeeklyFraction = src.QuotaArgonWeeklyFraction,
        QuotaArgonWeeklyResetTime = src.QuotaArgonWeeklyResetTime,
        ModelQuotas = src.ModelQuotas,
        LastSummaryGemWeeklyStandbyPulledDown = src.LastSummaryGemWeeklyStandbyPulledDown,
        LastSummary3pWeeklyStandbyPulledDown = src.LastSummary3pWeeklyStandbyPulledDown,
        LastSummaryArgonWeeklyStandbyPulledDown = src.LastSummaryArgonWeeklyStandbyPulledDown,
        LastReconcilePulledStandbyDown = src.LastReconcilePulledStandbyDown,
        GeminiRollbackFirstSeenAtUtc = src.GeminiRollbackFirstSeenAtUtc,
        GeminiRollbackResetRaw = src.GeminiRollbackResetRaw,
        GeminiRollbackStrikeCount = src.GeminiRollbackStrikeCount,
        ThirdPartyRollbackFirstSeenAtUtc = src.ThirdPartyRollbackFirstSeenAtUtc,
        ThirdPartyRollbackResetRaw = src.ThirdPartyRollbackResetRaw,
        ThirdPartyRollbackStrikeCount = src.ThirdPartyRollbackStrikeCount,
        ArgonRollbackFirstSeenAtUtc = src.ArgonRollbackFirstSeenAtUtc,
        ArgonRollbackResetRaw = src.ArgonRollbackResetRaw,
        ArgonRollbackStrikeCount = src.ArgonRollbackStrikeCount,
    };

    private static void CopyEvaluatedQuotaState(Profile src, Profile dst)
    {
        dst.SubscriptionTier = src.SubscriptionTier;
        dst.Plan = src.Plan;
        dst.IsPaidSubscription = src.IsPaidSubscription;
        dst.Quota5hFraction = src.Quota5hFraction;
        dst.Quota5hResetTime = src.Quota5hResetTime;
        dst.QuotaWeeklyFraction = src.QuotaWeeklyFraction;
        dst.QuotaWeeklyResetTime = src.QuotaWeeklyResetTime;
        dst.Quota3p5hFraction = src.Quota3p5hFraction;
        dst.Quota3p5hResetTime = src.Quota3p5hResetTime;
        dst.Quota3pWeeklyFraction = src.Quota3pWeeklyFraction;
        dst.Quota3pWeeklyResetTime = src.Quota3pWeeklyResetTime;
        dst.QuotaArgon5hFraction = src.QuotaArgon5hFraction;
        dst.QuotaArgon5hResetTime = src.QuotaArgon5hResetTime;
        dst.QuotaArgonWeeklyFraction = src.QuotaArgonWeeklyFraction;
        dst.QuotaArgonWeeklyResetTime = src.QuotaArgonWeeklyResetTime;
        dst.ModelQuotas = src.ModelQuotas;
        dst.LastSummaryGemWeeklyStandbyPulledDown = src.LastSummaryGemWeeklyStandbyPulledDown;
        dst.LastSummary3pWeeklyStandbyPulledDown = src.LastSummary3pWeeklyStandbyPulledDown;
        dst.LastSummaryArgonWeeklyStandbyPulledDown = src.LastSummaryArgonWeeklyStandbyPulledDown;
        dst.LastReconcilePulledStandbyDown = src.LastReconcilePulledStandbyDown;
        dst.GeminiRollbackFirstSeenAtUtc = src.GeminiRollbackFirstSeenAtUtc;
        dst.GeminiRollbackResetRaw = src.GeminiRollbackResetRaw;
        dst.GeminiRollbackStrikeCount = src.GeminiRollbackStrikeCount;
        dst.ThirdPartyRollbackFirstSeenAtUtc = src.ThirdPartyRollbackFirstSeenAtUtc;
        dst.ThirdPartyRollbackResetRaw = src.ThirdPartyRollbackResetRaw;
        dst.ThirdPartyRollbackStrikeCount = src.ThirdPartyRollbackStrikeCount;
        dst.ArgonRollbackFirstSeenAtUtc = src.ArgonRollbackFirstSeenAtUtc;
        dst.ArgonRollbackResetRaw = src.ArgonRollbackResetRaw;
        dst.ArgonRollbackStrikeCount = src.ArgonRollbackStrikeCount;
    }

    private enum ModelQuotaGroupKind { Gemini, ThirdParty, Argon }

    private static bool TryClassifyModelQuota(AgModelQuotaInfo? model, out ModelQuotaGroupKind group)
    {
        group = ModelQuotaGroupKind.Gemini;
        if (model == null || model.Disabled || !model.RemainingFraction.HasValue)
            return false;
        if (model.ModelId.StartsWith("tab_", StringComparison.OrdinalIgnoreCase) ||
            model.ModelId.StartsWith("chat_", StringComparison.OrdinalIgnoreCase))
            return false;

        if (model.ModelId.Contains("argon", StringComparison.OrdinalIgnoreCase))
        {
            group = ModelQuotaGroupKind.Argon;
            return true;
        }
        if (model.ModelId.Contains("claude", StringComparison.OrdinalIgnoreCase) ||
            model.ModelId.Contains("gpt", StringComparison.OrdinalIgnoreCase))
        {
            group = ModelQuotaGroupKind.ThirdParty;
            return true;
        }
        if (model.ModelId.Contains("gemini", StringComparison.OrdinalIgnoreCase))
        {
            group = ModelQuotaGroupKind.Gemini;
            return true;
        }
        return false;
    }

    private static bool IsPrematureJumpUnconfirmedByModels(
        double? prevFrac,
        string? prevResetRaw,
        double? candFrac,
        string? candResetRaw,
        bool isWeekly,
        ModelQuotaGroupKind groupKind,
        IReadOnlyList<AgModelQuotaInfo>? fetchedModels,
        DateTime nowUtc)
    {
        if (!prevFrac.HasValue || prevFrac.Value >= 0.95)
            return false;
        if (ParseResetUtc(prevResetRaw) is not { } prevRst || prevRst <= nowUtc.AddMinutes(10))
            return false;
        if (!candFrac.HasValue || candFrac.Value < 0.98)
            return false;
        if (ParseResetUtc(candResetRaw) is not { } candRst || candRst <= prevRst.AddMinutes(30))
            return false;

        if (fetchedModels == null || fetchedModels.Count == 0)
            return true;

        bool hasMatchingResetModel = false;
        bool hasNonWeeklyModel = false;
        bool hasWeeklyModel = false;
        foreach (var m in fetchedModels)
        {
            if (!TryClassifyModelQuota(m, out var g) || g != groupKind)
                continue;
            double rem = m.RemainingFraction!.Value;
            var mRst = ParseResetUtc(m.ResetTime);
            bool mIsBeyond5h = mRst.HasValue && (mRst.Value - nowUtc) > TimeSpan.FromHours(5.25);

            if (isWeekly)
            {
                if (mRst.HasValue && mRst.Value > nowUtc.AddHours(24))
                {
                    if (rem < 0.98) return true;
                    hasMatchingResetModel = true;
                }
            }
            else if (!mIsBeyond5h)
            {
                hasNonWeeklyModel = true;
                if (rem < 0.98) return true;
                if (mRst.HasValue && mRst.Value > prevRst.AddMinutes(30))
                    hasMatchingResetModel = true;
            }
            else
            {
                hasWeeklyModel = true;
                if (rem >= 0.98 && mRst.HasValue && mRst.Value > prevRst.AddMinutes(30))
                    hasMatchingResetModel = true;
            }
        }

        if (!isWeekly && !hasNonWeeklyModel && hasWeeklyModel)
            return false;

        return !hasMatchingResetModel;
    }

    internal static bool HasUnconfirmedPrematureResetJump(
        Profile prevSnapshot,
        Profile candidate,
        IReadOnlyList<AgModelQuotaInfo>? fetchedModels,
        DateTime nowUtc) =>
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaWeeklyFraction, prevSnapshot.QuotaWeeklyResetTime, candidate.QuotaWeeklyFraction, candidate.QuotaWeeklyResetTime, true, ModelQuotaGroupKind.Gemini, fetchedModels, nowUtc) ||
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime, candidate.Quota5hFraction, candidate.Quota5hResetTime, false, ModelQuotaGroupKind.Gemini, fetchedModels, nowUtc) ||
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3pWeeklyResetTime, candidate.Quota3pWeeklyFraction, candidate.Quota3pWeeklyResetTime, true, ModelQuotaGroupKind.ThirdParty, fetchedModels, nowUtc) ||
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime, candidate.Quota3p5hFraction, candidate.Quota3p5hResetTime, false, ModelQuotaGroupKind.ThirdParty, fetchedModels, nowUtc) ||
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgonWeeklyResetTime, candidate.QuotaArgonWeeklyFraction, candidate.QuotaArgonWeeklyResetTime, true, ModelQuotaGroupKind.Argon, fetchedModels, nowUtc) ||
        IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime, candidate.QuotaArgon5hFraction, candidate.QuotaArgon5hResetTime, false, ModelQuotaGroupKind.Argon, fetchedModels, nowUtc);

    internal static void RevertUnconfirmedPrematureJumps(
        Profile prevSnapshot,
        Profile candidate,
        IReadOnlyList<AgModelQuotaInfo>? fetchedModels,
        DateTime nowUtc)
    {
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaWeeklyFraction, prevSnapshot.QuotaWeeklyResetTime, candidate.QuotaWeeklyFraction, candidate.QuotaWeeklyResetTime, true, ModelQuotaGroupKind.Gemini, fetchedModels, nowUtc))
        {
            candidate.QuotaWeeklyFraction = prevSnapshot.QuotaWeeklyFraction;
            candidate.QuotaWeeklyResetTime = prevSnapshot.QuotaWeeklyResetTime;
        }
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime, candidate.Quota5hFraction, candidate.Quota5hResetTime, false, ModelQuotaGroupKind.Gemini, fetchedModels, nowUtc))
        {
            candidate.Quota5hFraction = prevSnapshot.Quota5hFraction;
            candidate.Quota5hResetTime = prevSnapshot.Quota5hResetTime;
        }
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3pWeeklyResetTime, candidate.Quota3pWeeklyFraction, candidate.Quota3pWeeklyResetTime, true, ModelQuotaGroupKind.ThirdParty, fetchedModels, nowUtc))
        {
            candidate.Quota3pWeeklyFraction = prevSnapshot.Quota3pWeeklyFraction;
            candidate.Quota3pWeeklyResetTime = prevSnapshot.Quota3pWeeklyResetTime;
        }
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime, candidate.Quota3p5hFraction, candidate.Quota3p5hResetTime, false, ModelQuotaGroupKind.ThirdParty, fetchedModels, nowUtc))
        {
            candidate.Quota3p5hFraction = prevSnapshot.Quota3p5hFraction;
            candidate.Quota3p5hResetTime = prevSnapshot.Quota3p5hResetTime;
        }
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgonWeeklyResetTime, candidate.QuotaArgonWeeklyFraction, candidate.QuotaArgonWeeklyResetTime, true, ModelQuotaGroupKind.Argon, fetchedModels, nowUtc))
        {
            candidate.QuotaArgonWeeklyFraction = prevSnapshot.QuotaArgonWeeklyFraction;
            candidate.QuotaArgonWeeklyResetTime = prevSnapshot.QuotaArgonWeeklyResetTime;
        }
        if (IsPrematureJumpUnconfirmedByModels(prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime, candidate.QuotaArgon5hFraction, candidate.QuotaArgon5hResetTime, false, ModelQuotaGroupKind.Argon, fetchedModels, nowUtc))
        {
            candidate.QuotaArgon5hFraction = prevSnapshot.QuotaArgon5hFraction;
            candidate.QuotaArgon5hResetTime = prevSnapshot.QuotaArgon5hResetTime;
        }
    }

    static double? AlignIfMatchingWindow(double? currentFraction, string? currentResetRaw, DateTime? modelResetUtc, double modelRemaining)
    {
        if (!currentFraction.HasValue || !modelResetUtc.HasValue) return currentFraction;
        var bResetUtc = ParseResetUtc(currentResetRaw);
        if (!bResetUtc.HasValue) return currentFraction;
        if (Math.Abs((bResetUtc.Value - modelResetUtc.Value).TotalSeconds) <= 60 && modelRemaining < currentFraction.Value)
            return modelRemaining;
        return currentFraction;
    }

    static bool PullStandbyBucketIfDisagreed(
        ref double? currentFraction,
        ref string? currentResetRaw,
        TimeSpan windowDuration,
        AgModelQuotaInfo? minLockedModel,
        DateTime nowUtc)
    {
        if (!currentFraction.HasValue || currentFraction.Value < 0.99 || minLockedModel == null || !minLockedModel.RemainingFraction.HasValue)
            return false;
        double mRem = minLockedModel.RemainingFraction.Value;
        if (mRem >= 0.95)
            return false;
        var mResetUtc = ParseResetUtc(minLockedModel.ResetTime);
        if (!mResetUtc.HasValue || mResetUtc.Value <= nowUtc.AddMinutes(-5) || mResetUtc.Value >= nowUtc + windowDuration - TimeSpan.FromMinutes(10))
            return false;

        var curResetUtc = ParseResetUtc(currentResetRaw);
        bool isCurrentStandby = !curResetUtc.HasValue || curResetUtc.Value >= nowUtc + windowDuration - TimeSpan.FromMinutes(15);
        if (isCurrentStandby)
        {
            currentFraction = mRem;
            currentResetRaw = minLockedModel.ResetTime;
            return true;
        }
        return false;
    }

    internal static bool ReconcileQuotaWithModels(
        Profile profile,
        List<AgModelQuotaInfo> modelQuotas,
        bool quotaGot,
        bool hasArgonGroupFound = false,
        DateTime? nowUtcOverride = null)
    {
        profile.LastReconcilePulledStandbyDown = false;
        if (modelQuotas == null || modelQuotas.Count == 0) return quotaGot;
        var nowUtc = nowUtcOverride ?? DateTime.UtcNow;

        bool hasActiveArgon = modelQuotas.Any(m => !m.Disabled && m.ModelId.Contains("argon", StringComparison.OrdinalIgnoreCase));
        if (!hasActiveArgon && !hasArgonGroupFound)
        {
            profile.QuotaArgon5hFraction = null;
            profile.QuotaArgon5hResetTime = null;
            profile.QuotaArgonWeeklyFraction = null;
            profile.QuotaArgonWeeklyResetTime = null;
        }

        AgModelQuotaInfo? gemFallback = null;
        bool gemFallbackIsWeekly = false;
        AgModelQuotaInfo? argonFallback = null;
        AgModelQuotaInfo? p3Fallback = null;

        AgModelQuotaInfo? gemMinLockedWeekly = null;
        AgModelQuotaInfo? gemMinLocked5h = null;
        AgModelQuotaInfo? p3MinLockedWeekly = null;
        AgModelQuotaInfo? p3MinLocked5h = null;
        AgModelQuotaInfo? argonMinLockedWeekly = null;
        AgModelQuotaInfo? argonMinLocked5h = null;

        static void TrackMin(ref AgModelQuotaInfo? slot, AgModelQuotaInfo candidate)
        {
            if (slot == null || candidate.RemainingFraction!.Value < slot.RemainingFraction!.Value)
                slot = candidate;
        }

        foreach (var m in modelQuotas)
        {
            if (m.Disabled || !m.RemainingFraction.HasValue) continue;
            if (m.ModelId.StartsWith("tab_", StringComparison.OrdinalIgnoreCase) ||
                m.ModelId.StartsWith("chat_", StringComparison.OrdinalIgnoreCase))
                continue;

            bool isArgon = m.ModelId.Contains("argon", StringComparison.OrdinalIgnoreCase);
            bool is3p = !isArgon && (m.ModelId.Contains("claude", StringComparison.OrdinalIgnoreCase) ||
                                     m.ModelId.Contains("gpt", StringComparison.OrdinalIgnoreCase));
            bool isGemini = !isArgon && !is3p && m.ModelId.Contains("gemini", StringComparison.OrdinalIgnoreCase);
            if (!isArgon && !is3p && !isGemini) continue;

            double rem = m.RemainingFraction.Value;
            var mResetUtc = ParseResetUtc(m.ResetTime);
            bool isWeeklyReset = mResetUtc.HasValue && (mResetUtc.Value - nowUtc).TotalHours > 24;
            bool isBeyond5hWindow = mResetUtc.HasValue && (mResetUtc.Value - nowUtc) > TimeSpan.FromHours(5.25);
            bool isLocked5h = mResetUtc.HasValue && mResetUtc.Value > nowUtc.AddMinutes(-5) &&
                              mResetUtc.Value < nowUtc + TimeSpan.FromHours(5) - TimeSpan.FromMinutes(10);
            bool isLockedWeekly = mResetUtc.HasValue && mResetUtc.Value > nowUtc.AddMinutes(-5) &&
                                  mResetUtc.Value < nowUtc + TimeSpan.FromDays(7) - TimeSpan.FromMinutes(10) &&
                                  (isBeyond5hWindow || !profile.IsProTier);

            if (quotaGot)
            {
                if (isArgon)
                {
                    profile.QuotaArgon5hFraction = AlignIfMatchingWindow(profile.QuotaArgon5hFraction, profile.QuotaArgon5hResetTime, mResetUtc, rem);
                    profile.QuotaArgonWeeklyFraction = AlignIfMatchingWindow(profile.QuotaArgonWeeklyFraction, profile.QuotaArgonWeeklyResetTime, mResetUtc, rem);
                }
                else if (is3p)
                {
                    profile.Quota3p5hFraction = AlignIfMatchingWindow(profile.Quota3p5hFraction, profile.Quota3p5hResetTime, mResetUtc, rem);
                    profile.Quota3pWeeklyFraction = AlignIfMatchingWindow(profile.Quota3pWeeklyFraction, profile.Quota3pWeeklyResetTime, mResetUtc, rem);
                }
                else
                {
                    profile.Quota5hFraction = AlignIfMatchingWindow(profile.Quota5hFraction, profile.Quota5hResetTime, mResetUtc, rem);
                    profile.QuotaWeeklyFraction = AlignIfMatchingWindow(profile.QuotaWeeklyFraction, profile.QuotaWeeklyResetTime, mResetUtc, rem);
                }
            }

            if (isArgon)
            {
                if (argonFallback == null || rem < argonFallback.RemainingFraction!.Value) argonFallback = m;
                if (isLockedWeekly) TrackMin(ref argonMinLockedWeekly, m);
                if (isLocked5h) TrackMin(ref argonMinLocked5h, m);
            }
            else if (is3p)
            {
                if (p3Fallback == null || rem < p3Fallback.RemainingFraction!.Value) p3Fallback = m;
                if (isLockedWeekly) TrackMin(ref p3MinLockedWeekly, m);
                if (isLocked5h) TrackMin(ref p3MinLocked5h, m);
            }
            else
            {
                if (gemFallback == null ||
                    (isWeeklyReset && !gemFallbackIsWeekly) ||
                    (isWeeklyReset == gemFallbackIsWeekly && rem < gemFallback.RemainingFraction!.Value))
                {
                    gemFallback = m;
                    gemFallbackIsWeekly = isWeeklyReset;
                }
                if (isLockedWeekly) TrackMin(ref gemMinLockedWeekly, m);
                if (isLocked5h) TrackMin(ref gemMinLocked5h, m);
            }
        }

        if (quotaGot)
        {
            double? g5 = profile.Quota5hFraction; string? g5R = profile.Quota5hResetTime;
            bool g5Pulled = PullStandbyBucketIfDisagreed(ref g5, ref g5R, TimeSpan.FromHours(5), gemMinLocked5h, nowUtc);
            profile.Quota5hFraction = g5; profile.Quota5hResetTime = g5R;

            double? gw = profile.QuotaWeeklyFraction; string? gwR = profile.QuotaWeeklyResetTime;
            bool gwPulled = PullStandbyBucketIfDisagreed(ref gw, ref gwR, TimeSpan.FromDays(7), gemMinLockedWeekly, nowUtc);
            profile.QuotaWeeklyFraction = gw; profile.QuotaWeeklyResetTime = gwR;
            profile.LastSummaryGemWeeklyStandbyPulledDown = gwPulled;

            double? p5 = profile.Quota3p5hFraction; string? p5R = profile.Quota3p5hResetTime;
            bool p5Pulled = PullStandbyBucketIfDisagreed(ref p5, ref p5R, TimeSpan.FromHours(5), p3MinLocked5h, nowUtc);
            profile.Quota3p5hFraction = p5; profile.Quota3p5hResetTime = p5R;

            double? pw = profile.Quota3pWeeklyFraction; string? pwR = profile.Quota3pWeeklyResetTime;
            bool pwPulled = PullStandbyBucketIfDisagreed(ref pw, ref pwR, TimeSpan.FromDays(7), p3MinLockedWeekly, nowUtc);
            profile.Quota3pWeeklyFraction = pw; profile.Quota3pWeeklyResetTime = pwR;
            profile.LastSummary3pWeeklyStandbyPulledDown = pwPulled;

            double? a5 = profile.QuotaArgon5hFraction; string? a5R = profile.QuotaArgon5hResetTime;
            bool a5Pulled = PullStandbyBucketIfDisagreed(ref a5, ref a5R, TimeSpan.FromHours(5), argonMinLocked5h, nowUtc);
            profile.QuotaArgon5hFraction = a5; profile.QuotaArgon5hResetTime = a5R;

            double? aw = profile.QuotaArgonWeeklyFraction; string? awR = profile.QuotaArgonWeeklyResetTime;
            bool awPulled = PullStandbyBucketIfDisagreed(ref aw, ref awR, TimeSpan.FromDays(7), argonMinLockedWeekly, nowUtc);
            profile.QuotaArgonWeeklyFraction = aw; profile.QuotaArgonWeeklyResetTime = awR;
            profile.LastSummaryArgonWeeklyStandbyPulledDown = awPulled;

            profile.LastReconcilePulledStandbyDown = g5Pulled || gwPulled || p5Pulled || pwPulled || a5Pulled || awPulled;
        }

        if (!quotaGot)
        {
            if (gemFallback != null)
            {
                profile.QuotaWeeklyFraction = gemFallback.RemainingFraction;
                profile.QuotaWeeklyResetTime = gemFallback.ResetTime;
                quotaGot = true;
            }
            if (argonFallback != null)
            {
                profile.QuotaArgonWeeklyFraction = argonFallback.RemainingFraction;
                profile.QuotaArgonWeeklyResetTime = argonFallback.ResetTime;
                quotaGot = true;
            }
            if (p3Fallback != null)
            {
                profile.Quota3pWeeklyFraction = p3Fallback.RemainingFraction;
                profile.Quota3pWeeklyResetTime = p3Fallback.ResetTime;
                quotaGot = true;
            }
        }
        else if (!profile.QuotaWeeklyFraction.HasValue && gemFallback != null)
        {
            profile.QuotaWeeklyFraction = gemFallback.RemainingFraction;
            profile.QuotaWeeklyResetTime = gemFallback.ResetTime;
        }

        return quotaGot;
    }

    /// <summary>
    /// 跨端点一致性与重置滚动发布防抖滞回保护：
    /// 1) Case A：当前周期尚未到期（prevFrac &lt; 0.92 且 prevResetUtc &gt; now + 10m），Summary 突跳至 &gt;= 0.98，
    ///    而同轮 fetchAvailableModels 显示对应窗口最低剩余 &lt; 0.90（跨端点不一致）→ 拒绝虚假/半发版 100%，恢复先前有效周期；
    /// 2) Case B：账号刚完成重置确认（prevFrac &gt;= 0.95、prevUpdatedAt 在近 30m 内且重置纪元起点 prevRst - window 在近 30m 内），
    ///    下一轮命中滞后副本导致配额骤降 &gt; 8% 且 resetTime 向过去倒退 &gt; 30m → 抑制脏读回跳，保持已确认的新周期（同周期正常消耗与单 5h 重置完全放行）。
    /// </summary>
    public static bool ApplyAntiGlitchAndRolloutGuard(
        Profile prevSnapshot,
        Profile candidate,
        IReadOnlyList<AgModelQuotaInfo>? fetchedModels,
        DateTime nowUtc)
    {
        if (prevSnapshot == null || candidate == null)
            return false;

        bool changed = false;

        // 继承上一快照的连贯回退计数，保证无论是 Clone 还是全新构造的 candidate 都能延续计数轨迹
        candidate.GeminiRollbackFirstSeenAtUtc = prevSnapshot.GeminiRollbackFirstSeenAtUtc;
        candidate.GeminiRollbackResetRaw = prevSnapshot.GeminiRollbackResetRaw;
        candidate.GeminiRollbackStrikeCount = prevSnapshot.GeminiRollbackStrikeCount;
        candidate.ThirdPartyRollbackFirstSeenAtUtc = prevSnapshot.ThirdPartyRollbackFirstSeenAtUtc;
        candidate.ThirdPartyRollbackResetRaw = prevSnapshot.ThirdPartyRollbackResetRaw;
        candidate.ThirdPartyRollbackStrikeCount = prevSnapshot.ThirdPartyRollbackStrikeCount;
        candidate.ArgonRollbackFirstSeenAtUtc = prevSnapshot.ArgonRollbackFirstSeenAtUtc;
        candidate.ArgonRollbackResetRaw = prevSnapshot.ArgonRollbackResetRaw;
        candidate.ArgonRollbackStrikeCount = prevSnapshot.ArgonRollbackStrikeCount;

        double? minGemFrac = null, minGemWeeklyFrac = null, minGem5hFrac = null, minGemNonWeeklyFrac = null;
        double? min3pFrac = null, min3pWeeklyFrac = null, min3p5hFrac = null, min3pNonWeeklyFrac = null;
        double? minArgonFrac = null, minArgonWeeklyFrac = null, minArgon5hFrac = null, minArgonNonWeeklyFrac = null;
        DateTime? minGemNonWeeklyRst = null, min3pNonWeeklyRst = null, minArgonNonWeeklyRst = null;

        static void MinVal(ref double? cur, double v)
        {
            if (!cur.HasValue || v < cur.Value) cur = v;
        }

        static void MinValWithReset(ref double? cur, ref DateTime? curRst, double v, DateTime? rst)
        {
            if (!cur.HasValue || v < cur.Value)
            {
                cur = v;
                curRst = rst;
            }
        }

        if (fetchedModels != null)
        {
            foreach (var m in fetchedModels)
            {
                if (!TryClassifyModelQuota(m, out var groupKind)) continue;

                double rem = m.RemainingFraction!.Value;
                var mRst = ParseResetUtc(m.ResetTime);
                bool isBeyond5h = mRst.HasValue && (mRst.Value - nowUtc) > TimeSpan.FromHours(5.25);
                bool isWithin5h = mRst.HasValue && mRst.Value > nowUtc.AddMinutes(-5) && (mRst.Value - nowUtc) <= TimeSpan.FromHours(5.25);

                if (groupKind == ModelQuotaGroupKind.Argon)
                {
                    MinVal(ref minArgonFrac, rem);
                    if (isBeyond5h) MinVal(ref minArgonWeeklyFrac, rem);
                    else MinValWithReset(ref minArgonNonWeeklyFrac, ref minArgonNonWeeklyRst, rem, mRst);
                    if (isWithin5h) MinVal(ref minArgon5hFrac, rem);
                }
                else if (groupKind == ModelQuotaGroupKind.ThirdParty)
                {
                    MinVal(ref min3pFrac, rem);
                    if (isBeyond5h) MinVal(ref min3pWeeklyFrac, rem);
                    else MinValWithReset(ref min3pNonWeeklyFrac, ref min3pNonWeeklyRst, rem, mRst);
                    if (isWithin5h) MinVal(ref min3p5hFrac, rem);
                }
                else
                {
                    MinVal(ref minGemFrac, rem);
                    if (isBeyond5h) MinVal(ref minGemWeeklyFrac, rem);
                    else MinValWithReset(ref minGemNonWeeklyFrac, ref minGemNonWeeklyRst, rem, mRst);
                    if (isWithin5h) MinVal(ref minGem5hFrac, rem);
                }
            }
        }

        // Pro 账号若 Summary 瞬时漏掉 5h 桶（candidate.Quota*5hFraction == null）且上一快照仍有未到期的 5h 周期，予以保留
        bool isPro = candidate.IsProTier || prevSnapshot.IsProTier;
        if (isPro && !candidate.Quota5hFraction.HasValue &&
            prevSnapshot.Quota5hFraction.HasValue &&
            ParseResetUtc(prevSnapshot.Quota5hResetTime) is { } prevG5Rst && prevG5Rst > nowUtc)
        {
            candidate.Quota5hFraction = prevSnapshot.Quota5hFraction;
            candidate.Quota5hResetTime = prevSnapshot.Quota5hResetTime;
            changed = true;
        }
        if (isPro && !candidate.Quota3p5hFraction.HasValue &&
            prevSnapshot.Quota3p5hFraction.HasValue &&
            ParseResetUtc(prevSnapshot.Quota3p5hResetTime) is { } prevP5Rst && prevP5Rst > nowUtc)
        {
            candidate.Quota3p5hFraction = prevSnapshot.Quota3p5hFraction;
            candidate.Quota3p5hResetTime = prevSnapshot.Quota3p5hResetTime;
            changed = true;
        }

        bool RejectPrematureJump(
            double? prevFrac,
            string? prevResetRaw,
            ref double? candFrac,
            ref string? candResetRaw,
            double? poolMinFrac,
            double? preferredAlignFrac)
        {
            if (prevFrac.HasValue && prevFrac.Value < 0.92 &&
                ParseResetUtc(prevResetRaw) is { } prevRst && prevRst > nowUtc.AddMinutes(10) &&
                candFrac.HasValue && candFrac.Value >= 0.98 &&
                poolMinFrac.HasValue && poolMinFrac.Value < 0.90)
            {
                candFrac = preferredAlignFrac.HasValue ? Math.Min(prevFrac.Value, preferredAlignFrac.Value) : prevFrac.Value;
                candResetRaw = prevResetRaw;
                changed = true;
                return true;
            }
            return false;
        }

        // 同组 5H 未重设矛盾校验：当未到期周限突然跳至 >= 98.5%（resetTime 向后顺延 > 30m）且 Models 未证明周限重置，
        // 而同组 5H 仍在旧周期内活跃消耗 (< 99.5%，例如 0.908/0.974 >= 0.90 导致通用 <0.90 阈值漏防)，绝不可能是全新 100% 周限，直接拒收。
        bool RejectStandbyWeeklyWithActive5h(
            double? prevWkFrac,
            string? prevWkResetRaw,
            ref double? candWkFrac,
            ref string? candWkResetRaw,
            double? modelWeeklyMinFrac,
            double? prev5hFrac,
            string? prev5hResetRaw,
            double? cand5hFrac,
            string? cand5hResetRaw,
            double? poolNonWeeklyMinFrac,
            DateTime? poolNonWeeklyMinResetUtc)
        {
            if (!prevWkFrac.HasValue || prevWkFrac.Value >= 0.95)
                return false;
            if (ParseResetUtc(prevWkResetRaw) is not { } prevWkRst || prevWkRst <= nowUtc.AddMinutes(10))
                return false;
            if (!candWkFrac.HasValue || candWkFrac.Value < 0.985)
                return false;
            if (ParseResetUtc(candWkResetRaw) is not { } candWkRst || candWkRst <= prevWkRst.AddMinutes(30))
                return false;
            if (modelWeeklyMinFrac.HasValue && modelWeeklyMinFrac.Value >= 0.98)
                return false;

            bool cand5hUsed = cand5hFrac.HasValue && cand5hFrac.Value < 0.995;
            double? active5hFrac = cand5hUsed ? cand5hFrac : poolNonWeeklyMinFrac;
            if (!active5hFrac.HasValue || active5hFrac.Value >= 0.995)
                return false;

            var active5hRst = cand5hUsed
                ? ParseResetUtc(cand5hResetRaw)
                : (poolNonWeeklyMinResetUtc ?? ParseResetUtc(cand5hResetRaw));
            bool active5hIsOldCycle = false;
            if (active5hRst.HasValue)
            {
                if (active5hRst.Value > nowUtc.AddMinutes(-5) &&
                    active5hRst.Value < nowUtc + TimeSpan.FromHours(5) - TimeSpan.FromMinutes(10))
                {
                    active5hIsOldCycle = true;
                }
                else if (ParseResetUtc(prev5hResetRaw) is { } p5Rst &&
                         Math.Abs((active5hRst.Value - p5Rst).TotalMinutes) <= 10)
                {
                    active5hIsOldCycle = true;
                }
            }
            else if (prev5hFrac.HasValue && prev5hFrac.Value < 0.995)
            {
                active5hIsOldCycle = true;
            }

            if (!active5hIsOldCycle)
                return false;

            candWkFrac = prevWkFrac.Value;
            candWkResetRaw = prevWkResetRaw;
            changed = true;
            return true;
        }

        // Case A: Gemini / 3P / Argon
        // 注意：5h 桶仅以非周限模型（!isBeyond5h）做直接跨端点否决，避免周限 < 90% 时误杀合法的 5h 单桶重置；
        //       当周限本身在本轮 Summary 中虚假跳至待机 1.0 且被 FetchModels 否决（含已被 Reconcile 拉低或同组 5H 仍在旧周期）时，同步拦截同源分裂 Summary 的 5h 假 100%。
        double? gemWkAlign = minGemWeeklyFrac ?? (!(prevSnapshot.Quota5hFraction.HasValue && prevSnapshot.Quota5hFraction.Value < 0.90) ? minGemFrac : null);
        double? gWkF = candidate.QuotaWeeklyFraction; string? gWkR = candidate.QuotaWeeklyResetTime;
        bool gemWkPrematureRejected = RejectPrematureJump(prevSnapshot.QuotaWeeklyFraction, prevSnapshot.QuotaWeeklyResetTime, ref gWkF, ref gWkR, minGemFrac, gemWkAlign);
        if (!gemWkPrematureRejected)
        {
            gemWkPrematureRejected = RejectStandbyWeeklyWithActive5h(
                prevSnapshot.QuotaWeeklyFraction, prevSnapshot.QuotaWeeklyResetTime,
                ref gWkF, ref gWkR,
                minGemWeeklyFrac,
                prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime,
                candidate.Quota5hFraction, candidate.Quota5hResetTime,
                minGemNonWeeklyFrac, minGemNonWeeklyRst);
        }
        candidate.QuotaWeeklyFraction = gWkF; candidate.QuotaWeeklyResetTime = gWkR;

        bool gemWkSplitSummaryDisagreed = gemWkPrematureRejected ||
            (candidate.LastSummaryGemWeeklyStandbyPulledDown &&
             prevSnapshot.QuotaWeeklyFraction is < 0.92 &&
             ParseResetUtc(prevSnapshot.QuotaWeeklyResetTime) is { } pGemWk && pGemWk > nowUtc.AddMinutes(10) &&
             minGemFrac is < 0.90);

        double? g5F = candidate.Quota5hFraction; string? g5R = candidate.Quota5hResetTime;
        RejectPrematureJump(prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime, ref g5F, ref g5R, minGemNonWeeklyFrac, minGem5hFrac ?? minGemNonWeeklyFrac);
        if (gemWkSplitSummaryDisagreed &&
            prevSnapshot.Quota5hFraction.HasValue && prevSnapshot.Quota5hFraction.Value < 0.995 &&
            ParseResetUtc(prevSnapshot.Quota5hResetTime) is { } pg5 && pg5 > nowUtc.AddMinutes(10) &&
            g5F.HasValue && g5F.Value >= 0.995 &&
            ParseResetUtc(g5R) is { } cg5 && cg5 > pg5.AddMinutes(20))
        {
            g5F = prevSnapshot.Quota5hFraction;
            g5R = prevSnapshot.Quota5hResetTime;
            changed = true;
        }
        candidate.Quota5hFraction = g5F; candidate.Quota5hResetTime = g5R;

        double? p3WkAlign = min3pWeeklyFrac ?? (!(prevSnapshot.Quota3p5hFraction.HasValue && prevSnapshot.Quota3p5hFraction.Value < 0.90) ? min3pFrac : null);
        double? pWkF = candidate.Quota3pWeeklyFraction; string? pWkR = candidate.Quota3pWeeklyResetTime;
        bool p3WkPrematureRejected = RejectPrematureJump(prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3pWeeklyResetTime, ref pWkF, ref pWkR, min3pFrac, p3WkAlign);
        if (!p3WkPrematureRejected)
        {
            p3WkPrematureRejected = RejectStandbyWeeklyWithActive5h(
                prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3pWeeklyResetTime,
                ref pWkF, ref pWkR,
                min3pWeeklyFrac,
                prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime,
                candidate.Quota3p5hFraction, candidate.Quota3p5hResetTime,
                min3pNonWeeklyFrac, min3pNonWeeklyRst);
        }
        candidate.Quota3pWeeklyFraction = pWkF; candidate.Quota3pWeeklyResetTime = pWkR;

        bool p3WkSplitSummaryDisagreed = p3WkPrematureRejected ||
            (candidate.LastSummary3pWeeklyStandbyPulledDown &&
             prevSnapshot.Quota3pWeeklyFraction is < 0.92 &&
             ParseResetUtc(prevSnapshot.Quota3pWeeklyResetTime) is { } p3pWk && p3pWk > nowUtc.AddMinutes(10) &&
             min3pFrac is < 0.90);

        double? p5F = candidate.Quota3p5hFraction; string? p5R = candidate.Quota3p5hResetTime;
        RejectPrematureJump(prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime, ref p5F, ref p5R, min3pNonWeeklyFrac, min3p5hFrac ?? min3pNonWeeklyFrac);
        if (p3WkSplitSummaryDisagreed &&
            prevSnapshot.Quota3p5hFraction.HasValue && prevSnapshot.Quota3p5hFraction.Value < 0.995 &&
            ParseResetUtc(prevSnapshot.Quota3p5hResetTime) is { } pp5 && pp5 > nowUtc.AddMinutes(10) &&
            p5F.HasValue && p5F.Value >= 0.995 &&
            ParseResetUtc(p5R) is { } cp5 && cp5 > pp5.AddMinutes(20))
        {
            p5F = prevSnapshot.Quota3p5hFraction;
            p5R = prevSnapshot.Quota3p5hResetTime;
            changed = true;
        }
        candidate.Quota3p5hFraction = p5F; candidate.Quota3p5hResetTime = p5R;

        double? argWkAlign = minArgonWeeklyFrac ?? (!(prevSnapshot.QuotaArgon5hFraction.HasValue && prevSnapshot.QuotaArgon5hFraction.Value < 0.90) ? minArgonFrac : null);
        double? aWkF = candidate.QuotaArgonWeeklyFraction; string? aWkR = candidate.QuotaArgonWeeklyResetTime;
        bool argWkPrematureRejected = RejectPrematureJump(prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgonWeeklyResetTime, ref aWkF, ref aWkR, minArgonFrac, argWkAlign);
        if (!argWkPrematureRejected)
        {
            argWkPrematureRejected = RejectStandbyWeeklyWithActive5h(
                prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgonWeeklyResetTime,
                ref aWkF, ref aWkR,
                minArgonWeeklyFrac,
                prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime,
                candidate.QuotaArgon5hFraction, candidate.QuotaArgon5hResetTime,
                minArgonNonWeeklyFrac, minArgonNonWeeklyRst);
        }
        candidate.QuotaArgonWeeklyFraction = aWkF; candidate.QuotaArgonWeeklyResetTime = aWkR;

        bool argWkSplitSummaryDisagreed = argWkPrematureRejected ||
            (candidate.LastSummaryArgonWeeklyStandbyPulledDown &&
             prevSnapshot.QuotaArgonWeeklyFraction is < 0.92 &&
             ParseResetUtc(prevSnapshot.QuotaArgonWeeklyResetTime) is { } pArgWk && pArgWk > nowUtc.AddMinutes(10) &&
             minArgonFrac is < 0.90);

        double? a5F = candidate.QuotaArgon5hFraction; string? a5R = candidate.QuotaArgon5hResetTime;
        RejectPrematureJump(prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime, ref a5F, ref a5R, minArgonNonWeeklyFrac, minArgon5hFrac ?? minArgonNonWeeklyFrac);
        if (argWkSplitSummaryDisagreed &&
            prevSnapshot.QuotaArgon5hFraction.HasValue && prevSnapshot.QuotaArgon5hFraction.Value < 0.995 &&
            ParseResetUtc(prevSnapshot.QuotaArgon5hResetTime) is { } pa5 && pa5 > nowUtc.AddMinutes(10) &&
            a5F.HasValue && a5F.Value >= 0.995 &&
            ParseResetUtc(a5R) is { } ca5 && ca5 > pa5.AddMinutes(20))
        {
            a5F = prevSnapshot.QuotaArgon5hFraction;
            a5R = prevSnapshot.QuotaArgon5hResetTime;
            changed = true;
        }
        candidate.QuotaArgon5hFraction = a5F; candidate.QuotaArgon5hResetTime = a5R;

        // Case B: 重置确认后 30 分钟内抑制滞后副本（resetTime 向过去倒退 > 30m）的脏读回跳；
        // 同时以 (prevRst - windowDuration) >= nowUtc - 30m 锚定不可变重置纪元起点，防止轮询刷新 QuotaUpdatedAt 造成窗口无限顺延锁死。
        // 额外破除误锁机制：
        // 1) 若 prevWk >= 0.98（声称刚重置）而同组 prev5h < 0.95 且 cand5h 延续同一 <5h 窗口，则 prevWk 属异常单桶跳满，立即解锁放行；
        // 2) 若连续 >= 3 次刷新且跨越 >= 2 分钟一致返回同一旧 resetTime，说明官服已确实回落/恢复原周期（如短暂降级恢复），解除 30m 锁定。
        bool prevRecentlyConfirmed = prevSnapshot.QuotaUpdatedAt.HasValue &&
                                     prevSnapshot.QuotaUpdatedAt.Value.ToUniversalTime() >= nowUtc.AddMinutes(-30);
        if (prevRecentlyConfirmed)
        {
            bool HasSplitWeeklyContradiction(
                double? prevWkFrac,
                double? prev5hFrac,
                string? prev5hResetRaw,
                double? cand5hFrac,
                string? cand5hResetRaw)
            {
                if (!prevWkFrac.HasValue || prevWkFrac.Value < 0.98)
                    return false;
                if (!prev5hFrac.HasValue || prev5hFrac.Value >= 0.95)
                    return false;
                if (ParseResetUtc(prev5hResetRaw) is not { } p5u || p5u <= nowUtc)
                    return false;
                return cand5hFrac.HasValue && cand5hFrac.Value < 0.95 &&
                       ParseResetUtc(cand5hResetRaw) is { } c5u &&
                       Math.Abs((c5u - p5u).TotalMinutes) <= 10;
            }

            static void ResetRollbackStreak(
                bool trackStreak,
                ref DateTime? firstSeenUtc,
                ref string? trackedResetRaw,
                ref int strikeCount)
            {
                if (!trackStreak) return;
                firstSeenUtc = null;
                trackedResetRaw = null;
                strikeCount = 0;
            }

            bool SuppressStaleRollback(
                double? prevFrac,
                string? prevResetRaw,
                TimeSpan windowDuration,
                ref double? candFrac,
                ref string? candResetRaw,
                ref DateTime? firstSeenUtc,
                ref string? trackedResetRaw,
                ref int strikeCount,
                bool trackStreak,
                bool bypassWeeklyLock,
                bool siblingWeeklyRolledBack,
                out bool unlockedByStreak)
            {
                unlockedByStreak = false;

                if (bypassWeeklyLock || !prevFrac.HasValue || prevFrac.Value < 0.95)
                {
                    ResetRollbackStreak(trackStreak, ref firstSeenUtc, ref trackedResetRaw, ref strikeCount);
                    return false;
                }
                if (ParseResetUtc(prevResetRaw) is not { } prevRst || (prevRst - windowDuration) < nowUtc.AddMinutes(-30))
                {
                    ResetRollbackStreak(trackStreak, ref firstSeenUtc, ref trackedResetRaw, ref strikeCount);
                    return false;
                }
                if (!candFrac.HasValue || ParseResetUtc(candResetRaw) is not { } candRst)
                {
                    ResetRollbackStreak(trackStreak, ref firstSeenUtc, ref trackedResetRaw, ref strikeCount);
                    return false;
                }

                double minDrop = siblingWeeklyRolledBack ? 0.005 : 0.08;
                if (candFrac.Value < prevFrac.Value - minDrop &&
                    candRst < prevRst.AddMinutes(-30))
                {
                    if (trackStreak)
                    {
                        bool sameTrackedEpoch = ParseResetUtc(trackedResetRaw) is { } prevTrackedRst &&
                                                Math.Abs((candRst - prevTrackedRst).TotalMinutes) <= 10;
                        if (sameTrackedEpoch)
                        {
                            strikeCount++;
                        }
                        else
                        {
                            firstSeenUtc = nowUtc;
                            trackedResetRaw = candResetRaw;
                            strikeCount = 1;
                        }

                        if (strikeCount >= 3 && firstSeenUtc.HasValue && (nowUtc - firstSeenUtc.Value) >= TimeSpan.FromMinutes(2))
                        {
                            ResetRollbackStreak(true, ref firstSeenUtc, ref trackedResetRaw, ref strikeCount);
                            unlockedByStreak = true;
                            return false;
                        }
                    }

                    candFrac = prevFrac;
                    candResetRaw = prevResetRaw;
                    changed = true;
                    return true;
                }

                ResetRollbackStreak(trackStreak, ref firstSeenUtc, ref trackedResetRaw, ref strikeCount);
                return false;
            }

            DateTime? gf = candidate.GeminiRollbackFirstSeenAtUtc; string? gr = candidate.GeminiRollbackResetRaw; int gs = candidate.GeminiRollbackStrikeCount;
            bool gemSplitBypass = HasSplitWeeklyContradiction(prevSnapshot.QuotaWeeklyFraction, prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime, candidate.Quota5hFraction, candidate.Quota5hResetTime);
            gWkF = candidate.QuotaWeeklyFraction; gWkR = candidate.QuotaWeeklyResetTime;
            bool gemWkRolledBack = SuppressStaleRollback(prevSnapshot.QuotaWeeklyFraction, prevSnapshot.QuotaWeeklyResetTime, TimeSpan.FromDays(7), ref gWkF, ref gWkR, ref gf, ref gr, ref gs, trackStreak: true, bypassWeeklyLock: gemSplitBypass, siblingWeeklyRolledBack: false, out bool gemUnlockedByStreak);
            candidate.QuotaWeeklyFraction = gWkF; candidate.QuotaWeeklyResetTime = gWkR;
            candidate.GeminiRollbackFirstSeenAtUtc = gf; candidate.GeminiRollbackResetRaw = gr; candidate.GeminiRollbackStrikeCount = gs;

            DateTime? dummyD = null; string? dummyS = null; int dummyI = 0;
            g5F = candidate.Quota5hFraction; g5R = candidate.Quota5hResetTime;
            SuppressStaleRollback(prevSnapshot.Quota5hFraction, prevSnapshot.Quota5hResetTime, TimeSpan.FromHours(5), ref g5F, ref g5R, ref dummyD, ref dummyS, ref dummyI, trackStreak: false, bypassWeeklyLock: gemSplitBypass || gemUnlockedByStreak, siblingWeeklyRolledBack: gemWkRolledBack, out _);
            candidate.Quota5hFraction = g5F; candidate.Quota5hResetTime = g5R;

            DateTime? pf = candidate.ThirdPartyRollbackFirstSeenAtUtc; string? pr = candidate.ThirdPartyRollbackResetRaw; int ps = candidate.ThirdPartyRollbackStrikeCount;
            bool p3SplitBypass = HasSplitWeeklyContradiction(prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime, candidate.Quota3p5hFraction, candidate.Quota3p5hResetTime);
            pWkF = candidate.Quota3pWeeklyFraction; pWkR = candidate.Quota3pWeeklyResetTime;
            bool p3WkRolledBack = SuppressStaleRollback(prevSnapshot.Quota3pWeeklyFraction, prevSnapshot.Quota3pWeeklyResetTime, TimeSpan.FromDays(7), ref pWkF, ref pWkR, ref pf, ref pr, ref ps, trackStreak: true, bypassWeeklyLock: p3SplitBypass, siblingWeeklyRolledBack: false, out bool p3UnlockedByStreak);
            candidate.Quota3pWeeklyFraction = pWkF; candidate.Quota3pWeeklyResetTime = pWkR;
            candidate.ThirdPartyRollbackFirstSeenAtUtc = pf; candidate.ThirdPartyRollbackResetRaw = pr; candidate.ThirdPartyRollbackStrikeCount = ps;

            p5F = candidate.Quota3p5hFraction; p5R = candidate.Quota3p5hResetTime;
            SuppressStaleRollback(prevSnapshot.Quota3p5hFraction, prevSnapshot.Quota3p5hResetTime, TimeSpan.FromHours(5), ref p5F, ref p5R, ref dummyD, ref dummyS, ref dummyI, trackStreak: false, bypassWeeklyLock: p3SplitBypass || p3UnlockedByStreak, siblingWeeklyRolledBack: p3WkRolledBack, out _);
            candidate.Quota3p5hFraction = p5F; candidate.Quota3p5hResetTime = p5R;

            DateTime? af = candidate.ArgonRollbackFirstSeenAtUtc; string? ar = candidate.ArgonRollbackResetRaw; int argStrikes = candidate.ArgonRollbackStrikeCount;
            bool argSplitBypass = HasSplitWeeklyContradiction(prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime, candidate.QuotaArgon5hFraction, candidate.QuotaArgon5hResetTime);
            aWkF = candidate.QuotaArgonWeeklyFraction; aWkR = candidate.QuotaArgonWeeklyResetTime;
            bool argWkRolledBack = SuppressStaleRollback(prevSnapshot.QuotaArgonWeeklyFraction, prevSnapshot.QuotaArgonWeeklyResetTime, TimeSpan.FromDays(7), ref aWkF, ref aWkR, ref af, ref ar, ref argStrikes, trackStreak: true, bypassWeeklyLock: argSplitBypass, siblingWeeklyRolledBack: false, out bool argUnlockedByStreak);
            candidate.QuotaArgonWeeklyFraction = aWkF; candidate.QuotaArgonWeeklyResetTime = aWkR;
            candidate.ArgonRollbackFirstSeenAtUtc = af; candidate.ArgonRollbackResetRaw = ar; candidate.ArgonRollbackStrikeCount = argStrikes;

            a5F = candidate.QuotaArgon5hFraction; a5R = candidate.QuotaArgon5hResetTime;
            SuppressStaleRollback(prevSnapshot.QuotaArgon5hFraction, prevSnapshot.QuotaArgon5hResetTime, TimeSpan.FromHours(5), ref a5F, ref a5R, ref dummyD, ref dummyS, ref dummyI, trackStreak: false, bypassWeeklyLock: argSplitBypass || argUnlockedByStreak, siblingWeeklyRolledBack: argWkRolledBack, out _);
            candidate.QuotaArgon5hFraction = a5F; candidate.QuotaArgon5hResetTime = a5R;
        }
        else
        {
            candidate.GeminiRollbackFirstSeenAtUtc = null; candidate.GeminiRollbackResetRaw = null; candidate.GeminiRollbackStrikeCount = 0;
            candidate.ThirdPartyRollbackFirstSeenAtUtc = null; candidate.ThirdPartyRollbackResetRaw = null; candidate.ThirdPartyRollbackStrikeCount = 0;
            candidate.ArgonRollbackFirstSeenAtUtc = null; candidate.ArgonRollbackResetRaw = null; candidate.ArgonRollbackStrikeCount = 0;
        }

        return changed;
    }

    internal static void ParseQuotaSummary(Profile profile, string json, DateTime? nowUtcOverride = null)
        => ParseQuotaSummary(profile, json, out _, nowUtcOverride);

    internal static void ParseQuotaSummary(Profile profile, string json, out bool hasArgonGroupFound, DateTime? nowUtcOverride = null)
    {
        hasArgonGroupFound = false;
        profile.LastSummaryGemWeeklyStandbyPulledDown = false;
        profile.LastSummary3pWeeklyStandbyPulledDown = false;
        profile.LastSummaryArgonWeeklyStandbyPulledDown = false;
        profile.LastReconcilePulledStandbyDown = false;
        try
        {
            var nowUtc = nowUtcOverride ?? DateTime.UtcNow;
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("groups", out var groups)) return;

            bool isFree = !profile.IsProTier;

            // 按具体配额桶粒度跟踪本批响应实际返回的桶，避免组内仅返回 weekly 时将仍处于有效期内的 5h 桶误清为 null
            bool hasGeminiGroup = false;
            bool has3pGroupFound = false;
            bool hasGem5h = false, hasGemWeekly = false;
            bool has3p5h = false, has3pWeekly = false;
            bool hasArgon5h = false, hasArgonWeekly = false;

            double? newQuota5hFraction = null;
            string? newQuota5hResetTime = null;
            double? newQuotaWeeklyFraction = null;
            string? newQuotaWeeklyResetTime = null;

            double? newQuota3p5hFraction = null;
            string? newQuota3p5hResetTime = null;
            double? newQuota3pWeeklyFraction = null;
            string? newQuota3pWeeklyResetTime = null;

            double? newQuotaArgon5hFraction = null;
            string? newQuotaArgon5hResetTime = null;
            double? newQuotaArgonWeeklyFraction = null;
            string? newQuotaArgonWeeklyResetTime = null;

            foreach (var group in groups.EnumerateArray())
            {
                var groupName = group.TryGetProperty("displayName", out var gn) ? gn.GetString() ?? "" : "";
                bool isArgonGroup = groupName.Contains("Argon", StringComparison.OrdinalIgnoreCase);
                bool is3pGroup = groupName.Contains("Claude", StringComparison.OrdinalIgnoreCase) || groupName.Contains("GPT", StringComparison.OrdinalIgnoreCase);

                if (!group.TryGetProperty("buckets", out var buckets)) continue;

                foreach (var bucket in buckets.EnumerateArray())
                {
                    var bucketId = bucket.TryGetProperty("bucketId", out var bId) ? bId.GetString() ?? "" : "";
                    var window = bucket.TryGetProperty("window", out var w) ? w.GetString() ?? "" : "";
                    string? resetTime = bucket.TryGetProperty("resetTime", out var rt) && rt.ValueKind == JsonValueKind.String
                        ? rt.GetString()
                        : null;
                    double? resolvedFraction = TryResolveBucketFraction(bucket, "remainingFraction", resetTime, nowUtc);
                    if (!resolvedFraction.HasValue)
                        continue;
                    double fraction = resolvedFraction.Value;

                    bool is5h = bucketId.Contains("5h", StringComparison.OrdinalIgnoreCase) || window.Equals("5h", StringComparison.OrdinalIgnoreCase);
                    bool isWeekly = bucketId.Contains("weekly", StringComparison.OrdinalIgnoreCase) || window.Equals("weekly", StringComparison.OrdinalIgnoreCase);

                    bool isArgon = isArgonGroup || bucketId.Contains("argon", StringComparison.OrdinalIgnoreCase);
                    bool is3p = bucketId.StartsWith("3p", StringComparison.OrdinalIgnoreCase) || is3pGroup;

                    if (isArgon)
                    {
                        hasArgonGroupFound = true;
                        if (is5h)
                        {
                            hasArgon5h = true;
                            newQuotaArgon5hFraction = fraction;
                            newQuotaArgon5hResetTime = resetTime;
                        }
                        else if (isWeekly)
                        {
                            hasArgonWeekly = true;
                            newQuotaArgonWeeklyFraction = fraction;
                            newQuotaArgonWeeklyResetTime = resetTime;
                        }
                    }
                    else if (is3p)
                    {
                        has3pGroupFound = true;
                        if (is5h)
                        {
                            has3p5h = true;
                            newQuota3p5hFraction = fraction;
                            newQuota3p5hResetTime = resetTime;
                        }
                        else if (isWeekly)
                        {
                            has3pWeekly = true;
                            newQuota3pWeeklyFraction = fraction;
                            newQuota3pWeeklyResetTime = resetTime;
                        }
                    }
                    else
                    {
                        hasGeminiGroup = true;
                        if (is5h)
                        {
                            hasGem5h = true;
                            newQuota5hFraction = fraction;
                            newQuota5hResetTime = resetTime;
                        }
                        else if (isWeekly)
                        {
                            hasGemWeekly = true;
                            newQuotaWeeklyFraction = fraction;
                            newQuotaWeeklyResetTime = resetTime;
                        }
                    }
                }
            }

            if (hasGeminiGroup)
            {
                if (hasGem5h)
                {
                    profile.Quota5hFraction = newQuota5hFraction;
                    profile.Quota5hResetTime = newQuota5hResetTime;
                }
                else if (profile.Quota5hFraction.HasValue &&
                         !(profile.IsProTier && ParseResetUtc(profile.Quota5hResetTime) is { } prevG5Utc && prevG5Utc > nowUtc))
                {
                    profile.Quota5hFraction = null;
                    profile.Quota5hResetTime = null;
                }

                if (hasGemWeekly)
                {
                    profile.QuotaWeeklyFraction = newQuotaWeeklyFraction;
                    profile.QuotaWeeklyResetTime = newQuotaWeeklyResetTime;
                }
            }

            if (has3pGroupFound)
            {
                if (has3p5h)
                {
                    profile.Quota3p5hFraction = newQuota3p5hFraction;
                    profile.Quota3p5hResetTime = newQuota3p5hResetTime;
                }
                else if (profile.Quota3p5hFraction.HasValue &&
                         !(profile.IsProTier && ParseResetUtc(profile.Quota3p5hResetTime) is { } prevP5Utc && prevP5Utc > nowUtc))
                {
                    profile.Quota3p5hFraction = null;
                    profile.Quota3p5hResetTime = null;
                }

                if (has3pWeekly)
                {
                    profile.Quota3pWeeklyFraction = newQuota3pWeeklyFraction;
                    profile.Quota3pWeeklyResetTime = newQuota3pWeeklyResetTime;
                }
            }

            if (hasArgonGroupFound)
            {
                if (hasArgon5h)
                {
                    profile.QuotaArgon5hFraction = newQuotaArgon5hFraction;
                    profile.QuotaArgon5hResetTime = newQuotaArgon5hResetTime;
                }
                if (hasArgonWeekly)
                {
                    profile.QuotaArgonWeeklyFraction = newQuotaArgonWeeklyFraction;
                    profile.QuotaArgonWeeklyResetTime = newQuotaArgonWeeklyResetTime;
                }
                profile.IsPaidSubscription = true;
            }
            else if (isFree)
            {
                profile.QuotaArgon5hFraction = null;
                profile.QuotaArgon5hResetTime = null;
                profile.QuotaArgonWeeklyFraction = null;
                profile.QuotaArgonWeeklyResetTime = null;
                profile.IsPaidSubscription = false;
            }
            // 注意：若非免费号且当前响应未返回 Argon 组，绝对严禁主动将 IsPaidSubscription 改为 false！
            // 防止因端点差异或滚动发布导致付费订阅版与体验版在后台轮询中反复横跳跳变。

            // 订阅阶梯双向精准校准：
            // 1) 无 3P、无 5H、无 Argon 且先前无活跃付费/Pro 证据：保持 Plus（若 ParseTier 已定为 Plus）或校准为 Starter 免费号；
            // 2) 若 ParseTier 已确认为 Plus (g1-plus-tier) 或 Starter，且仅有 weekly 桶（无任何 5H/Argon），
            //    同样保持对应档位并清理 5H/Argon 残留，保留 weekly 配额（Gemini + 3P weekly）；
            // 3) 只有实际返回了 5H 或 Argon 池，或原非 Starter/Plus 且含 3P/5H/Argon 时才认定为 Pro。
            bool hasPreservedProEvidence = profile.IsPaidSubscription == true ||
                                           (profile.Quota5hFraction.HasValue && ParseResetUtc(profile.Quota5hResetTime) is { } r5 && r5 > nowUtc) ||
                                           (profile.Quota3pWeeklyFraction.HasValue && ParseResetUtc(profile.Quota3pWeeklyResetTime) is { } r3w && r3w > nowUtc);
            bool isStarterOnlyGemini = !has3pGroupFound && !hasGem5h && !hasArgonGroupFound && !hasPreservedProEvidence;
            bool currentlyStarter = profile.SubscriptionTier?.Contains("Starter", StringComparison.OrdinalIgnoreCase) == true;
            bool currentlyPlus = profile.SubscriptionTier?.Contains("Plus", StringComparison.OrdinalIgnoreCase) == true;
            if (hasGeminiGroup && isStarterOnlyGemini && !profile.IsUltra)
            {
                var keptTier = currentlyPlus ? "Google AI Plus" : "Starter";
                profile.SubscriptionTier = keptTier;
                profile.Plan = keptTier;
                profile.IsPaidSubscription = false;
                profile.Quota5hFraction = null;
                profile.Quota5hResetTime = null;
                profile.Quota3p5hFraction = null;
                profile.Quota3p5hResetTime = null;
                profile.Quota3pWeeklyFraction = null;
                profile.Quota3pWeeklyResetTime = null;
                profile.QuotaArgon5hFraction = null;
                profile.QuotaArgon5hResetTime = null;
                profile.QuotaArgonWeeklyFraction = null;
                profile.QuotaArgonWeeklyResetTime = null;
            }
            else if ((has3pGroupFound || hasGem5h || hasArgonGroupFound) && !profile.IsUltra)
            {
                if (currentlyPlus || currentlyStarter)
                {
                    // 仅当真正出现付费专属的 Argon 组时才允许从 Starter/Plus 升格为 Pro；
                    // Google 现已对免费版（free-tier）开放 3p-5h 限流池，绝不可凭 has5hBucket 误判为 Pro。
                    if (hasArgonGroupFound)
                    {
                        profile.SubscriptionTier = "Google AI Pro";
                        profile.Plan = "Google AI Pro";
                    }
                    else
                    {
                        var keptTier = currentlyPlus ? "Google AI Plus" : "Starter";
                        profile.SubscriptionTier = keptTier;
                        profile.Plan = keptTier;
                        profile.IsPaidSubscription = false;
                        if (!hasGem5h)
                        {
                            profile.Quota5hFraction = null;
                            profile.Quota5hResetTime = null;
                        }
                        if (!has3p5h)
                        {
                            profile.Quota3p5hFraction = null;
                            profile.Quota3p5hResetTime = null;
                        }
                        profile.QuotaArgon5hFraction = null;
                        profile.QuotaArgon5hResetTime = null;
                        profile.QuotaArgonWeeklyFraction = null;
                        profile.QuotaArgonWeeklyResetTime = null;
                    }
                }
                else if (string.IsNullOrEmpty(profile.SubscriptionTier))
                {
                    // 仅在 loadCodeAssist 失败导致档位完全未知时，若同时有 Gemini 5H 或 Argon 才暂判为 Pro，否则归为 Starter
                    var inferredTier = (hasGem5h || hasArgonGroupFound) ? "Google AI Pro" : "Starter";
                    profile.SubscriptionTier = inferredTier;
                    profile.Plan = inferredTier;
                }
            }
        }
        catch { }
    }


    internal static void ParseTier(Profile profile, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            bool isKnownStarterOrPlus = profile.SubscriptionTier != null &&
                                        (profile.SubscriptionTier.Contains("Starter", StringComparison.OrdinalIgnoreCase) ||
                                         profile.SubscriptionTier.Contains("Plus", StringComparison.OrdinalIgnoreCase));

            // 1. 优先识别 paidTier：Ultra 最高优；其次 g1-plus-tier / Plus 识别为 Google AI Plus；再其次 Starter 免费档
            if (root.TryGetProperty("paidTier", out var paidTier) && paidTier.ValueKind == JsonValueKind.Object)
            {
                var paidId = paidTier.TryGetProperty("id", out var pi) ? pi.GetString() : null;
                var paidName = paidTier.TryGetProperty("name", out var pn) ? pn.GetString() : null;
                var paidDesc = paidTier.TryGetProperty("description", out var pd) ? pd.GetString() : null;

                if ((!string.IsNullOrWhiteSpace(paidName) && paidName.Contains("Ultra", StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(paidId) && paidId.Contains("ultra", StringComparison.OrdinalIgnoreCase)))
                {
                    var ultraTier = !string.IsNullOrWhiteSpace(paidName) ? paidName : "Google AI Ultra";
                    profile.SubscriptionTier = ultraTier;
                    profile.Plan = ultraTier;
                    return;
                }

                if (string.Equals(paidId, "g1-plus-tier", StringComparison.OrdinalIgnoreCase) ||
                    (paidName?.Contains("Plus", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    profile.SubscriptionTier = "Google AI Plus";
                    profile.Plan = "Google AI Plus";
                    profile.IsPaidSubscription = false;
                    return;
                }

                if (string.Equals(paidId, "free-tier", StringComparison.OrdinalIgnoreCase) ||
                    (paidName?.Contains("Starter", StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (paidDesc?.Contains("Starter", StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    profile.SubscriptionTier = "Starter";
                    profile.Plan = "Starter";
                    profile.IsPaidSubscription = false;
                    return;
                }

                if (string.Equals(paidId, "g1-pro-tier", StringComparison.OrdinalIgnoreCase))
                {
                    var proTier = !string.IsNullOrWhiteSpace(paidName) ? paidName : "Google AI Pro";
                    profile.SubscriptionTier = proTier;
                    profile.Plan = proTier;
                    return;
                }
            }

            if (root.TryGetProperty("currentTier", out var currTier) &&
                currTier.TryGetProperty("name", out var currName) &&
                !string.IsNullOrWhiteSpace(currName.GetString()))
            {
                var tier = currName.GetString();
                if (tier != null)
                {
                    if (tier.Contains("Plus", StringComparison.OrdinalIgnoreCase))
                    {
                        profile.SubscriptionTier = "Google AI Plus";
                        profile.Plan = "Google AI Plus";
                        return;
                    }
                    if (tier.Contains("Ultra", StringComparison.OrdinalIgnoreCase) ||
                        tier.Contains("Starter", StringComparison.OrdinalIgnoreCase))
                    {
                        profile.SubscriptionTier = tier;
                        profile.Plan = tier;
                        return;
                    }
                }
            }

            // 2. 若已知该账号已被确认为 Starter / Plus，绝不被 paidTier 的推荐升配选项（"Google AI Pro"）覆盖
            if (isKnownStarterOrPlus) return;

            // 3. 初始未确定阶梯时，若 paidTier 存在且非 Starter 则暂赋候选，后续由 ParseQuotaSummary 结合真实配额池最终校准
            if (root.TryGetProperty("paidTier", out var pt) &&
                pt.TryGetProperty("name", out var pn2) &&
                !string.IsNullOrWhiteSpace(pn2.GetString()))
            {
                var tier = pn2.GetString();
                if (string.IsNullOrEmpty(profile.SubscriptionTier))
                {
                    profile.SubscriptionTier = tier;
                    profile.Plan = tier;
                }
            }
        }
        catch { }
    }
}
