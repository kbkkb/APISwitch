using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using APISwitch.Services;

namespace APISwitch;

public partial class App
{
    static async Task RunSelfTest()
    {
        var sb = new StringBuilder();
        var sandbox = Path.Combine(Path.GetTempPath(), "apiswitch-selftest-home");
        if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true);
        Environment.SetEnvironmentVariable("APISWITCH_HOME", sandbox);
        var home = Services.ClaudeCli.HomeDir;
        sb.AppendLine("home=" + home);

        Directory.CreateDirectory(Path.Combine(home, ".claude"));
        File.WriteAllText(Path.Combine(home, ".claude", "settings.json"),
            "{\"permissions\":{\"allow\":[\"Bash(ls)\"]},\"hooks\":{\"PreToolUse\":[]},\"env\":{\"ANTHROPIC_BASE_URL\":\"http://old\",\"OTHER_ENV\":\"keep-me\"}}");
        Directory.CreateDirectory(Path.Combine(home, ".codex"));
        File.WriteAllText(Path.Combine(home, ".codex", "config.toml"),
            "# my comment\nmodel = \"gpt-old\"\nnotify = [\"a\", \"b\"]\n\n[desktop]\nfollowUpQueueMode = \"queue\"\n");
        File.WriteAllText(Path.Combine(home, ".codex", "auth.json"), "{\"tokens\":{\"old\":\"login\"}}");

        var relay = new Models.ClaudeProvider
        {
            Name = "TestRelay",
            BaseUrl = "https://relay.test/v1",
            AuthToken = "sk-test",
            Model = "claude-x",
            ExtraEnv = new Dictionary<string, string> { ["ANTHROPIC_DEFAULT_SONNET_MODEL"] = "sonnet-x" },
        };
        Services.ClaudeCli.Apply(relay);
        sb.AppendLine("claude_current=" + Services.ClaudeCli.CurrentBaseUrl());
        sb.AppendLine("claude_settings=" + File.ReadAllText(Services.ClaudeCli.SettingsPath));

        Services.ClaudeCli.Apply(new Models.ClaudeProvider { Name = "官方", IsOfficial = true });
        sb.AppendLine("claude_after_official=" + (Services.ClaudeCli.CurrentBaseUrl() ?? "official"));
        sb.AppendLine("claude_settings_official=" + File.ReadAllText(Services.ClaudeCli.SettingsPath));

        var codexRelay = new Models.CodexProvider
        {
            Name = "Test Relay",
            BaseUrl = "https://relay.test/v1",
            WireApi = "responses",
            ApiKey = "sk-test",
            Model = "gpt-test",
        };
        Services.CodexCli.Apply(codexRelay);
        sb.AppendLine("codex_current=" + Services.CodexCli.CurrentProviderId());
        sb.AppendLine("codex_config=" + File.ReadAllText(Services.CodexCli.ConfigPath));
        sb.AppendLine("codex_auth=" + File.ReadAllText(Services.CodexCli.AuthPath));

        Services.CodexCli.Apply(new Models.CodexProvider { Name = "官方", IsOfficial = true });
        sb.AppendLine("codex_after_official=" + (Services.CodexCli.CurrentProviderId() ?? "official"));
        sb.AppendLine("codex_auth_official=" + File.ReadAllText(Services.CodexCli.AuthPath));

        var appdata = Path.Combine(sandbox, "appdata");
        Environment.SetEnvironmentVariable("APISWITCH_APPDATA", appdata);
        Directory.CreateDirectory(Path.Combine(appdata, "Claude"));
        File.WriteAllText(Path.Combine(appdata, "Claude", "claude_desktop_config.json"),
            "{\"mcpServers\":{\"unityMCP\":{\"command\":\"uvx\"}}}");

        var desktopRelay = new Models.ClaudeProvider
        {
            Name = "TestRelay",
            BaseUrl = "https://relay.test",
            AuthToken = "sk-test",
            Model = "claude-sonnet-4-5",
            SmallFastModel = "claude-haiku-4-5",
        };
        Services.ClaudeDesktopCli.Apply(desktopRelay);
        sb.AppendLine("desktop_current=" + Services.ClaudeDesktopCli.CurrentGatewayUrl());
        sb.AppendLine("desktop_config=" + File.ReadAllText(Services.ClaudeDesktopCli.ConfigPath));
        Services.ClaudeDesktopCli.Apply(new Models.ClaudeProvider { Name = "官方", IsOfficial = true });
        sb.AppendLine("desktop_after_official=" + (Services.ClaudeDesktopCli.CurrentGatewayUrl() ?? "official"));
        sb.AppendLine("desktop_config_official=" + File.ReadAllText(Services.ClaudeDesktopCli.ConfigPath));

        var ocPath = Services.OpenCodeCli.ConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(ocPath)!);
        File.WriteAllText(ocPath, "{\"$schema\":\"x\",\"mcp\":{\"a\":1},\"plugin\":[\"p1\"],\"provider\":{\"old\":{\"npm\":\"@ai-sdk/openai-compatible\",\"options\":{\"baseURL\":\"http://o\"}}}}");
        var ocP = new Models.OpenCodeProvider
        {
            Id = "test-oc",
            Npm = "@ai-sdk/openai-compatible",
            BaseUrl = "https://oc.test/v1",
            ApiKey = "sk-test",
            ModelsJson = "{\"model-a\":{}}",
        };
        Services.OpenCodeCli.SaveProvider(ocP, setDefaultModel: true, defaultModelId: "model-a");
        sb.AppendLine("oc_current=" + Services.OpenCodeCli.CurrentModel());
        sb.AppendLine("oc_providers=" + string.Join(",", Services.OpenCodeCli.ProviderIds()));
        sb.AppendLine("oc_config=" + File.ReadAllText(ocPath).Replace('\n', ' '));
        Services.OpenCodeCli.DeleteProvider("test-oc");
        sb.AppendLine("oc_after_delete=" + string.Join(",", Services.OpenCodeCli.ProviderIds()));

        Services.PiCli.AuthPath.GetHashCode();
        var piAuth = Path.Combine(sandbox, ".pi", "agent");
        Environment.SetEnvironmentVariable("APISWITCH_HOME", sandbox);
        Directory.CreateDirectory(piAuth);
        File.WriteAllText(Path.Combine(piAuth, "auth.json"), "{\"openai\":{\"type\":\"api_key\"}}");
        File.WriteAllText(Path.Combine(piAuth, "settings.json"), "{\"defaultProvider\":\"openai\",\"defaultModel\":\"gpt-x\",\"theme\":\"dark\"}");
        var acc = Services.PiCli.Capture("snap-1");
        sb.AppendLine("pi_capture=" + acc.DefaultProvider + "/" + acc.DefaultModel);
        File.WriteAllText(Path.Combine(piAuth, "auth.json"), "{\"openrouter\":{\"type\":\"api_key\"}}");
        File.WriteAllText(Path.Combine(piAuth, "settings.json"), "{\"defaultProvider\":\"openrouter\",\"defaultModel\":\"r1\"}");
        sb.AppendLine("pi_changed_current=" + Services.PiCli.MatchesCurrent(acc));
        Services.PiCli.Restore(acc);
        sb.AppendLine("pi_after_restore=" + Services.PiCli.CurrentDefaults().Provider + "/" + Services.PiCli.CurrentDefaults().Model);

        // Pi 默认模型 + contextWindow 写入链路断言
        try
        {
            Services.PiCli.SaveProvider(new Models.PiProvider
            {
                Id = "test-pi",
                Name = "Test Pi",
                BaseUrl = "https://pi.test/v1",
                ApiKey = "sk-pi",
                Api = "openai-completions",
                CustomModels = new List<Models.ProviderModelEntry>
                {
                    new() { Id = "m1", Name = "M1", ContextWindow = "1m" },
                    new() { Id = "m2", Name = "M2", ContextWindow = "128k" },
                },
                DefaultModel = "m1",
            }, setDefaultModel: true, defaultModelId: "m1");

            var piModelsJson = File.ReadAllText(Services.PiCli.ModelsPath);
            sb.AppendLine("pi_save_has_default=" + piModelsJson.Contains("test-pi"));
            sb.AppendLine("pi_models_ctx_1m=" + piModelsJson.Contains("1048576"));
            sb.AppendLine("pi_models_ctx_128k=" + piModelsJson.Contains("131072"));

            var (piProv, piModel) = Services.PiCli.CurrentDefaults();
            sb.AppendLine("pi_default_model=" + piProv + "/" + piModel);

            // OpenCode 默认模型写入链路断言
            Services.OpenCodeCli.SaveProvider(new Models.OpenCodeProvider
            {
                Id = "test-oc",
                Name = "Test OC",
                Npm = "@ai-sdk/openai-compatible",
                BaseUrl = "https://oc.test/v1",
                ApiKey = "sk-oc",
                DefaultModel = "model-a",
            }, setDefaultModel: true, defaultModelId: "model-a");

            var ocCur = Services.OpenCodeCli.CurrentModel();
            sb.AppendLine("oc_default_model=" + (ocCur ?? "unset"));
        }
        catch (Exception ex)
        {
            sb.AppendLine("pi_oc_default_model_err=" + ex.Message);
        }

        try
        {
            var mw = new MainWindow { Visibility = Visibility.Hidden };
            for (int i = 0; i < mw.Tabs.Items.Count; i++)
            {
                mw.Tabs.SelectedIndex = i;
                mw.UpdateLayout();
            }
            mw.Close();
            sb.AppendLine("ui_tabs_render=ok");
        }
        catch (Exception ex)
        {
            sb.AppendLine("ui_tabs_render_err=" + ex);
        }

        // 用量监控窗口：覆盖 5 个视图页签、筛选条、图表模式切换与 Antigravity 专属额度视角
        try
        {
            var umw = new Dialogs.UsageMonitorWindow { Visibility = Visibility.Hidden };
            umw.UpdateLayout();
            umw.TabAgentsRadio.IsChecked = true;
            umw.UpdateLayout();
            umw.TabModelsRadio.IsChecked = true;
            umw.UpdateLayout();
            umw.TabCallsRadio.IsChecked = true;
            umw.UpdateLayout();
            umw.ChartModeHeatmapRadio.IsChecked = true;
            umw.UpdateLayout();
            umw.SearchBox.Text = "claude";
            umw.UpdateLayout();
            umw.SearchBox.Text = "";
            // 极端悬殊日用量回归探测（避免高/低谷差距 > 1000 万倍时 Math.Clamp min>max 崩溃）
            umw.TestRenderExtremeTrend(new List<Services.UsageStorage.DailyTotal>
            {
                new("2026-11-14", 500_000_000, 1_000_000, 200),
                new("2026-11-15", 0, 15, 1),
                new("2026-11-16", 10, 5, 1),
            });
            umw.ChartModeBarRadio.IsChecked = true;
            umw.TestRenderExtremeTrend(new List<Services.UsageStorage.DailyTotal>
            {
                new("2026-11-14", 500_000_000, 1_000_000, 200),
                new("2026-11-15", 0, 15, 1),
                new("2026-11-16", 10, 5, 1),
            });
            umw.TabProvidersRadio.IsChecked = true;
            var pills = umw.ClientFilterList.Items.OfType<Dialogs.UsageMonitorWindow.ClientFilterItemVM>().ToList();
            if (pills.Count != 11 || !pills[0].IsSelected || pills.Count(p => p.IsSelected) != 1)
                throw new Exception($"ClientFilterList initial state mismatch: count={pills.Count}, first={pills.FirstOrDefault()?.IsSelected}");
            umw.SelectAgentFilter(Services.UsageStorage.AgentCodex);
            if (!pills.Any(p => p.Agent == Services.UsageStorage.AgentCodex && p.IsSelected) || pills[0].IsSelected)
                throw new Exception("ClientFilterList failed to select single agent");
            umw.SelectAgentFilter(null);
            if (!pills[0].IsSelected || pills.Count(p => p.IsSelected) != 1)
                throw new Exception("ClientFilterList failed to restore All");
            umw.UpdateLayout();
            umw.Close();
            sb.AppendLine("ui_usage_monitor_render=ok");
        }
        catch (Exception ex)
        {
            sb.AppendLine("ui_usage_monitor_render_err=" + ex);
        }
        // ===== 思考强度（模型级）写入断言 =====
        try
        {
            // 1) Codex：全局兜底 = 各模型最高档（per-model 由代理按请求模型注入）
            Services.CodexCli.Apply(new Models.CodexProvider
            {
                Id = "test-codex-think",
                Name = "Test Codex Think",
                BaseUrl = "https://codex.test/v1",
                WireApi = "responses",
                ApiKey = "sk-cx",
                Model = "gpt-5",
                CustomModels = new List<Models.ProviderModelEntry>
                {
                    new() { Id = "gpt-5", Name = "GPT-5", ThinkingEffort = "low" },
                    new() { Id = "gpt-5-mini", Name = "GPT-5 mini", ThinkingEffort = "high" },
                },
            });
            var codexCfg = File.ReadAllText(Services.CodexCli.ConfigPath);
            sb.AppendLine("think_codex_written=" + codexCfg.Contains("model_reasoning_effort = \"high\""));
            Services.CodexCli.Apply(new Models.CodexProvider { Name = "官方", IsOfficial = true });
            sb.AppendLine("think_codex_cleared=" + !File.ReadAllText(Services.CodexCli.ConfigPath).Contains("model_reasoning_effort"));

            // 2) Claude CLI：env 兜底 = 映射表最高预算（low=4096 / high=32768）
            Services.ClaudeCli.Apply(new Models.ClaudeProvider
            {
                Name = "TestClaudeThink",
                BaseUrl = "https://claude.test",
                AuthToken = "sk-t",
                WireApi = "anthropic",
                AccessMode = "mapping",
                ModelMappings = new List<Models.ClaudeModelMapping>
                {
                    new() { Role = "Sonnet", Model = "claude-sonnet-x", ThinkingEffort = "low" },
                    new() { Role = "Opus", Model = "claude-opus-x", ThinkingEffort = "high" },
                },
            });
            var claudeSettings = File.ReadAllText(Services.ClaudeCli.SettingsPath);
            sb.AppendLine("think_claude_written=" + claudeSettings.Contains("\"MAX_THINKING_TOKENS\": \"32768\""));
            Services.ClaudeCli.Apply(new Models.ClaudeProvider { Name = "官方", IsOfficial = true });
            sb.AppendLine("think_claude_cleared=" + !File.ReadAllText(Services.ClaudeCli.SettingsPath).Contains("MAX_THINKING_TOKENS"));

            // 3) Pi：models[] 按模型 reasoning + settings modelThinkingLevels
            Services.PiCli.SaveProvider(new Models.PiProvider
            {
                Id = "test-pi-think",
                Name = "Test Pi Think",
                BaseUrl = "https://pi.test/v1",
                ApiKey = "sk-pi",
                CustomModels = new List<Models.ProviderModelEntry>
                {
                    new() { Id = "m1", Name = "M1", ContextWindow = "1m", ThinkingEffort = "medium" },
                    new() { Id = "m2", Name = "M2", ContextWindow = "1m" },
                },
            });
            var piModels = File.ReadAllText(Services.PiCli.ModelsPath);
            sb.AppendLine("think_pi_reasoning=" + piModels.Contains("\"reasoning\": true"));
            var piSettings = File.ReadAllText(Services.PiCli.SettingsPath);
            sb.AppendLine("think_pi_level_map=" + piSettings.Contains("\"test-pi-think/m1\": \"medium\""));

            // 4) OpenCode：per-model options（仅配置了的模型带 options）
            Services.OpenCodeCli.SaveProvider(new Models.OpenCodeProvider
            {
                Id = "test-oc-think",
                Name = "Test OC Think",
                Npm = "@ai-sdk/openai-compatible",
                BaseUrl = "https://oc.test/v1",
                ApiKey = "sk-oc",
                CustomModels = new List<Models.ProviderModelEntry>
                {
                    new() { Id = "m1", Name = "M1", ThinkingEffort = "high" },
                    new() { Id = "m2", Name = "M2" },
                },
            });
            var ocCfg = File.ReadAllText(Services.OpenCodeCli.ConfigPath);
            sb.AppendLine("think_oc_reasoning_effort=" + ocCfg.Contains("\"reasoningEffort\": \"high\""));
            sb.AppendLine("think_oc_no_effort_model_clean=" + (ocCfg.Split("\"m2\"").Length <= 2));

            Services.OpenCodeCli.SaveProvider(new Models.OpenCodeProvider
            {
                Id = "test-oc-think-anth",
                Name = "Test OC Think Anth",
                Npm = "@ai-sdk/anthropic",
                BaseUrl = "https://oc2.test/v1",
                ApiKey = "sk-oc2",
                CustomModels = new List<Models.ProviderModelEntry>
                {
                    new() { Id = "m1", Name = "M1", ThinkingEffort = "low" },
                },
            });
            var ocCfg2 = File.ReadAllText(Services.OpenCodeCli.ConfigPath);
            sb.AppendLine("think_oc_thinking_budget=" + ocCfg2.Contains("\"budgetTokens\": 4096"));
        }
        catch (Exception ex)
        {
            sb.AppendLine("think_channels_err=" + ex.Message);
        }
        // ===== Antigravity 激活引擎断言 =====
        try
        {
            // 1) Claude 候选模型动态筛选：sonnet 优先 + 版本升序（最老优先）
            var claudePicked = Services.AgQuotaService.ResolveClaudeModels(new List<string>
            {
                "gemini-2.5-flash", "claude-opus-4-6", "claude-sonnet-4-6", "claude-sonnet-4-5", "gpt-5"
            });
            sb.AppendLine("ag_claude_pick=" + string.Join(",", claudePicked));

            // 1b) Gemini 候选：无 low/lite 后缀的新模型（如 gemini-3.5-flash）也必须被选中；
            //     有空列表时必须返回空（绝不硬编码猜测模型名）
            var geminiPicked = Services.AgQuotaService.ResolveGeminiModels(new List<string>
            {
                "gemini-3.5-pro", "gemini-3.5-flash", "gemini-2.5-pro", "claude-sonnet-4-6"
            });
            sb.AppendLine("ag_gemini_pick=" + string.Join(",", geminiPicked));
            sb.AppendLine("ag_gemini_empty=" + Services.AgQuotaService.ResolveGeminiModels(new List<string>()).Count);
            sb.AppendLine("ag_claude_empty=" + Services.AgQuotaService.ResolveClaudeModels(new List<string>()).Count);

            // 2) SSE 候选判定：合法 candidates → true；含 text 字段的错误 JSON → false
            sb.AppendLine("ag_sse_valid=" + Services.AgQuotaService.IsValidCandidateData(
                "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hi\"}]}}]}"));
            sb.AppendLine("ag_sse_error_json=" + Services.AgQuotaService.IsValidCandidateData(
                "{\"error\":{\"message\":\"text field mentioned but failed\"}}"));

            // 3) 三态徽章文本：已激活 / 用尽倒计时 / 待激活
            var pAct = new Models.Profile { IsActivated = true, ActivationLatencyMs = 850 };
            sb.AppendLine("ag_status_activated=" + pAct.ActivationStatusText);
            var pExh = new Models.Profile { IsActivated = false, QuotaExhaustedResetAt = DateTime.UtcNow.AddMinutes(95) };
            sb.AppendLine("ag_status_exhausted=" + pExh.ActivationStatusText);
            var pNone = new Models.Profile();
            sb.AppendLine("ag_status_pending=" + pNone.ActivationStatusText);

            // 3b) QuotaExhausted 标志语义：未来重置→倒计时；已过重置→待激活（非“失败”）
            var pExhFuture = new Models.Profile { IsActivated = false, QuotaExhausted = true, QuotaExhaustedResetAt = DateTime.UtcNow.AddHours(2) };
            sb.AppendLine("ag_exhausted_future=" + pExhFuture.ActivationStatusText);
            var pExhPast = new Models.Profile { IsActivated = false, QuotaExhausted = true, QuotaExhaustedResetAt = DateTime.UtcNow.AddHours(-1) };
            sb.AppendLine("ag_exhausted_past=" + pExhPast.ActivationStatusText);
            var pRealFail = new Models.Profile { IsActivated = false, ActivationError = "token" };
            sb.AppendLine("ag_real_fail=" + pRealFail.ActivationStatusText);

            // 3c) 关键回归：配额已恢复但 429 遗留标记未清时，不得再显示倒计时
            var pStale = new Models.Profile
            {
                IsActivated = false,
                QuotaExhausted = true,
                QuotaExhaustedResetAt = DateTime.UtcNow.AddHours(3),
                Quota5hFraction = 0.85,
                QuotaWeeklyFraction = 0.62,
                Quota5hResetTime = DateTime.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            };
            sb.AppendLine("ag_stale_no_countdown=" + pStale.ActivationStatusText);
            // 3d) 仍处用尽且重置时间在未来 → 显示倒计时（含天级格式）
            var pTrueExh = new Models.Profile
            {
                IsActivated = false,
                Quota5hFraction = 0.01,
                QuotaWeeklyFraction = 0.004,
                Quota5hResetTime = DateTime.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ssZ"),
                QuotaWeeklyResetTime = DateTime.UtcNow.AddDays(5).AddHours(22).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            };
            sb.AppendLine("ag_true_exhausted=" + pTrueExh.ActivationStatusText);
            // 4) 批量激活按钮可见（曾误置 Collapsed 导致功能不可达）
            var mw2 = new MainWindow { Visibility = Visibility.Hidden };
            var batchBtn = mw2.FindName("BatchActivateBtn") as System.Windows.Controls.Control;
            sb.AppendLine("ag_batch_btn=" + (batchBtn != null && batchBtn.Visibility == Visibility.Visible ? "visible" : "hidden"));
            mw2.Close();
            // 4b) 最小化回归：点标题栏"-"必须最小化到任务栏（任务栏按钮可见、状态为 Minimized），
            //     而不是收进系统托盘。收托盘只属于"关闭窗口"路径。
            try
            {
                var minWin = new MainWindow { Visibility = Visibility.Hidden };
                minWin.MinimizeToTaskbar();
                sb.AppendLine("min_state=" + (minWin.WindowState == WindowState.Minimized ? "minimized" : "normal"));
                sb.AppendLine("min_taskbar=" + (minWin.ShowInTaskbar ? "shown" : "hidden"));
                sb.AppendLine("min_visible=" + (minWin.IsVisible ? "visible" : "hidden"));
                // 4c) 关闭到托盘回归：窗口与任务栏按钮都必须消失
                minWin.MinimizeToTray();
                sb.AppendLine("tray_min_taskbar=" + (minWin.ShowInTaskbar ? "shown" : "hidden"));
                sb.AppendLine("tray_min_visible=" + (minWin.IsVisible ? "visible" : "hidden"));
                sb.AppendLine("tray_min_state=" + (minWin.WindowState == WindowState.Minimized ? "minimized" : "normal"));
                minWin.Close();
            }
            catch (Exception ex)
            {
                sb.AppendLine("tray_probe_err=" + ex.Message);
            }
            // 4d) CLI 失败分类回归（用户截图中的真实报因）：
            //     exit=0 的 JSON 里带 error 必须判失败；"模型不被接受"与"参数用法错误"都要识别出来，
            //     否则不会降级参数、也不会换下一个可用模型。
            try
            {
                var json = "{\"conversation_id\":\"\",\"status\":\"ERROR\",\"response\":\"\",\"error\":\"invalid model selection (--model\\\"gemini-2.5-flash-lite\\\" --effort \\\"low\\\"): --effort is not supported\"}";
                var err = Services.AgCliService.ExtractJsonError(json);
                sb.AppendLine("cli_json_error=" + (err ?? "null"));
                sb.AppendLine("cli_is_model=" + Services.AgCliService.IsModelError(json));
                sb.AppendLine("cli_is_usage=" + Services.AgCliService.IsUsageError(0, json));
                // 成功输出不得被误判为错误
                sb.AppendLine("cli_json_ok_ignored=" + (Services.AgCliService.ExtractJsonError("{\"status\":\"OK\",\"response\":\"hi\"}") == null));
                // 配额类错误要能被识别（不该去换模型/降级参数）
                var quota = "{\"status\":\"ERROR\",\"error\":\"429 RESOURCE_EXHAUSTED: quota exceeded\"}";
                sb.AppendLine("cli_quota_error=" + (Services.AgCliService.ExtractJsonError(quota) ?? "null"));
            }
            catch (Exception ex)
            {
                sb.AppendLine("cli_probe_err=" + ex.Message);
            }
            // 4e) 模型排序回归：CLI 激活必须"最新优先"，
            //     老模型（gemini-2.5 等）多已被官方下线，先试它只会白白卡很久再失败。
            try
            {
                var ordered = Services.AgQuotaService.OrderByVersionDescending(new List<string>
                {
                    "gemini-2.5-flash-lite", "gemini-3.8-flash-low", "gemini-3-pro", "gemini-2.5-pro",
                });
                sb.AppendLine("cli_model_order=" + string.Join(",", ordered));
            }
            catch (Exception ex)
            {
                sb.AppendLine("cli_order_err=" + ex.Message);
            }
            // 4f) CLI 自报模型解析 + 最便宜挑选（用真实 CLI 输出做回归）：
            //     CLI 的模型名是带思考档位的显示名，和 Google API 的命名不是一套，
            // // 必须按 CLI 自报的列表选，否则永远 "model not recognized"。
            try
            {
                var raw = "error: invalid model selection (--model \"__x__\" --effort \"\"): model __x__ is not recognized as a known model or custom model in settings\n" +
                           "Available models:\n" +
                           "  Gemini 3.8 Flash (High)\n  Gemini 3.8 Flash (Medium)\n  Gemini 3.8 Flash (Low)\n" +
                           "  Gemini 3.7 Flash (High)\n  Gemini 3.7 Flash (Medium)\n  Gemini 3.7 Flash (Low)\n" +
                           "  Gemini 3.6 Flash (High)\n  Gemini 3.6 Flash (Medium)\n  Gemini 3.6 Flash (Low)\n" +
                           "  Gemini 3.1 Pro (High)\n  Gemini 3.1 Pro (Low)\n" +
                           "  Claude Sonnet 4.6 (Thinking)\n  Claude Opus 4.6 (Thinking)\n  GPT-OSS 120B (Medium)";
                var parsed = Services.AgCliService.ParseAvailableModels(raw);
                sb.AppendLine("cli_parsed_count=" + parsed.Count);
                sb.AppendLine("cli_parsed_first=" + (parsed.Count > 0 ? parsed[0] : "none"));
                var gem = Services.AgCliService.PickCheapest(parsed, geminiPool: true);
                var tp = Services.AgCliService.PickCheapest(parsed, geminiPool: false);
                sb.AppendLine("cli_pick_gemini=" + (gem.Count > 0 ? gem[0] : "none"));
                sb.AppendLine("cli_pick_thirdparty=" + (tp.Count > 0 ? tp[0] : "none"));
                // 没有该章节时不得凭空造模型
                sb.AppendLine("cli_parse_empty_ok=" + (Services.AgCliService.ParseAvailableModels("some other error").Count == 0));
            }
            catch (Exception ex)
            {
                sb.AppendLine("cli_parse_err=" + ex.Message);
            }
            // 4g) 忙碌遮罩不得禁用整个窗口：
            //     窗口一旦 IsEnabled=false，点击它只会激活窗口而不派发点击，
            //     且部分自定义按钮样式没有禁用态视觉反馈，界面看着正常却点不动。
            try
            {
                var busyWin = new MainWindow { Visibility = Visibility.Hidden };
                busyWin.SetBusy("selftest");
                sb.AppendLine("busy_window_enabled=" + (busyWin.IsEnabled ? "yes" : "no"));
                sb.AppendLine("busy_overlay=" + (busyWin.BusyOverlay.Visibility == Visibility.Visible ? "visible" : "hidden"));
                busyWin.ClearBusy();
                sb.AppendLine("busy_after_clear=" + (busyWin.BusyOverlay.Visibility == Visibility.Visible ? "visible" : "hidden"));
                busyWin.Close();
            }
            catch (Exception ex)
            {
                sb.AppendLine("busy_probe_err=" + ex.Message);
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("ag_activation_err=" + ex.Message);
        }
        // ProviderDialog 各模式的默认模型区可见性断言（防回归）
        try
        {
            foreach (var mode in new Dialogs.ProviderDialogMode[]
            {
                Dialogs.ProviderDialogMode.Pi,
                Dialogs.ProviderDialogMode.OpenCode,
                Dialogs.ProviderDialogMode.Codex,
                Dialogs.ProviderDialogMode.Claude,
            })
            {
                var dlg = new Dialogs.ProviderDialog(mode, null);
                var panel = dlg.FindName("DirectModelPanel");
                var combo = dlg.FindName("ModelCombo");
                var vis = (panel is System.Windows.UIElement el && el.Visibility == Visibility.Visible) ? "visible" : "hidden";
                sb.AppendLine("pd_" + mode + "_default_model_panel=" + vis);
                sb.AppendLine("pd_" + mode + "_model_combo=" + (combo != null ? "yes" : "no"));
                dlg.Close();
            }
            // 4h) 批量激活取消按钮：默认隐藏（不占工具栏），点击后由代码显出
            try
            {
                var mwC = new MainWindow { Visibility = Visibility.Hidden };
                var cancelBtn = mwC.FindName("BusyCancelBtn") as System.Windows.Controls.Control;
                sb.AppendLine("batch_cancel_exists=" + (cancelBtn != null));
                sb.AppendLine("batch_cancel_hidden_by_default=" + (cancelBtn != null && cancelBtn.Visibility != Visibility.Visible));
                // 关键回归：取消按钮必须位于忙碌遮罩内部。遮罩盖住整个窗口，
                // 放在工具栏上会被遮罩挡住点不到（用户实际遇到的问题）。
                var inOverlay = false;
                for (System.Windows.DependencyObject? d = cancelBtn; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                {
                    if (ReferenceEquals(d, mwC.BusyOverlay)) { inOverlay = true; break; }
                }
                sb.AppendLine("batch_cancel_inside_overlay=" + inOverlay);
                mwC.Close();
            }
            catch (Exception ex)
            {
                sb.AppendLine("batch_cancel_err=" + ex.Message);
            }

            sb.AppendLine("pd_dialog_probe=ok");

            // Bilingual release notes probe
            try
            {
                var testBody = "## 简体中文\r\n- 中文日志条目\r\n## English\r\n- English log entry";
                var (zhParsed, enParsed) = ReleaseNotesHelper.ParseBilingual(testBody);
                var zhOk = zhParsed.Contains("中文日志条目");
                var enOk = enParsed.Contains("English log entry");

                var localZh = ReleaseNotesHelper.GetLocalReleaseNotes("0.3.2", "zh-CN");
                var localEn = ReleaseNotesHelper.GetLocalReleaseNotes("0.3.2", "en-US");
                var localZhOk = !string.IsNullOrEmpty(localZh);
                var localEnOk = !string.IsNullOrEmpty(localEn);

                var uInfo = new UpdateInfo
                {
                    ReleaseNotesZh = zhParsed,
                    ReleaseNotesEn = enParsed
                };
                var uZh = uInfo.GetLocalizedReleaseNotes("zh-CN");
                var uEn = uInfo.GetLocalizedReleaseNotes("en-US");

                var commentBody = "## 简体中文\r\n<!-- lang:zh -->\r\n中文更新条目\r\n<!-- /lang:zh -->\r\n## English\r\n<!-- lang:en -->\r\nEnglish update item\r\n<!-- /lang:en -->";
                var (cZh, cEn) = ReleaseNotesHelper.ParseBilingual(commentBody, "9.9.9");
                var commentTagsOk = cZh.Contains("中文更新条目") && !cZh.Contains("English update") && cEn.Contains("English update item");

                var navEnglishOnly = "[English](RELEASE_NOTES.md) | [简体中文](RELEASE_NOTES_zh.md)\r\n# APISwitch Release Notes\r\n## APISwitch v9.9.9 Release Notes\r\n• Pure English entry";
                var (nZh, nEn) = ReleaseNotesHelper.ParseBilingual(navEnglishOnly, "9.9.9");
                var navBypassOk = string.IsNullOrEmpty(nZh) && nEn.Contains("Pure English entry");

                sb.AppendLine($"bilingual_probe=ok;zhParsed={zhOk};enParsed={enOk};localZh={localZhOk};localEn={localEnOk};uZh={!string.IsNullOrEmpty(uZh)};uEn={!string.IsNullOrEmpty(uEn)};commentTagsOk={commentTagsOk};navBypassOk={navBypassOk}");
            }
            catch (Exception ex)
            {
                sb.AppendLine("bilingual_probe_err=" + ex.Message);
            }
            // Anti-flapping and quota merging regression probe
            try
            {
                var pPaid = new Models.Profile
                {
                    Email = "test-paid@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 0.8,
                    QuotaArgonWeeklyFraction = 0.45
                };

                // 1) 2-group JSON (Gemini + 3P, no Argon) should NOT demote IsPaidSubscription or wipe Argon quota
                var json2Group = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.75}]},{\"displayName\":\"Claude and GPT models\",\"buckets\":[{\"bucketId\":\"3p-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.99}]}]}";
                AgQuotaService.ParseQuotaSummary(pPaid, json2Group);

                var demotePrevented = pPaid.IsPaidSubscription == true &&
                                      pPaid.QuotaArgonWeeklyFraction == 0.45 &&
                                      pPaid.QuotaWeeklyFraction == 0.75 &&
                                      pPaid.IsPaidPro && !pPaid.IsPromoPro;

                // 2) 3-group JSON (includes Argon) should update Argon and maintain Paid Pro
                var json3Group = "{\"groups\":[{\"displayName\":\"Gemini 4 Argon\",\"buckets\":[{\"bucketId\":\"gemini-argon-wtu-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.40}]},{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.70}]}]}";
                AgQuotaService.ParseQuotaSummary(pPaid, json3Group);

                var argonUpdated = pPaid.IsPaidSubscription == true &&
                                   pPaid.QuotaArgonWeeklyFraction == 0.40 &&
                                   pPaid.QuotaWeeklyFraction == 0.70 &&
                                   pPaid.IsPaidPro;

                // 3) Promo Pro profile without Argon should remain IsPromoPro
                var pPromo = new Models.Profile
                {
                    Email = "test-promo@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = false
                };
                AgQuotaService.ParseQuotaSummary(pPromo, json2Group);
                var promoOk = pPromo.IsPromoPro && !pPromo.IsPaidPro;

                // 4) Starter 纯免费账号：仅有常规 Gemini 周配额，无任何 3P、5H、Argon
                // 即使 loadCodeAssist 曾被 paidTier 赋为 Google AI Pro，在此必须精准校准为 Starter 免费版，杜绝被误标为 Pro 体验版
                var pStarter = new Models.Profile
                {
                    Email = "test-starter@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro"
                };
                var jsonStarter = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.60}]}]}";
                AgQuotaService.ParseQuotaSummary(pStarter, jsonStarter);
                var starterOk = !pStarter.IsProTier &&
                                !pStarter.IsPromoPro &&
                                !pStarter.IsPaidPro &&
                                pStarter.SubscriptionTier == "Starter" &&
                                pStarter.TierDisplay == I18nService.T("Ag.TierStarterFree");

                // 5) Google AI Plus 账号：loadCodeAssist 返回 g1-plus-tier / "Antigravity Starter Quota"，
                // 且 retrieveUserQuotaSummary 同时返回 gemini-weekly + 3p-weekly（无 5h / 无 Argon），曾误升 Pro 或归为 Starter，并残留 Argon 0%
                var pPlus3p = new Models.Profile
                {
                    Email = "test-plus-3p@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    QuotaArgonWeeklyFraction = 0.0,
                    Quota5hFraction = 1.0
                };
                AgQuotaService.ParseTier(pPlus3p, "{\"paidTier\":{\"id\":\"g1-plus-tier\",\"name\":\"Antigravity Starter Quota\",\"description\":\"Antigravity Starter Quota\"}}");
                var jsonStarterWith3p = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":1.0}]},{\"displayName\":\"Claude and GPT models\",\"buckets\":[{\"bucketId\":\"3p-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.95}]}]}";
                AgQuotaService.ParseQuotaSummary(pPlus3p, jsonStarterWith3p, out var starterHasArgon);
                AgQuotaService.ReconcileQuotaWithModels(pPlus3p, new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-argon-disabled", Disabled = true }
                }, quotaGot: true, hasArgonGroupFound: starterHasArgon);
                var plus3pOk = pPlus3p.SubscriptionTier == "Google AI Plus" &&
                               pPlus3p.IsPlus &&
                               !pPlus3p.IsProTier &&
                               !pPlus3p.IsPaidPro &&
                               pPlus3p.TierDisplay == I18nService.T("Ag.TierPlus") &&
                               !pPlus3p.QuotaArgonWeeklyFraction.HasValue &&
                               !pPlus3p.Quota5hFraction.HasValue &&
                               Math.Abs((pPlus3p.Quota3pWeeklyFraction ?? 0) - 0.95) < 1e-6;

                // 6) 同 ResetTime 窗口下，fetchAvailableModels 返回更低的实时剩余百分比时应主动校准汇总桶
                var pRec = new Models.Profile
                {
                    Email = "test-reconcile@example.com",
                    SubscriptionTier = "Google AI Pro",
                    QuotaArgonWeeklyFraction = 0.99,
                    QuotaArgonWeeklyResetTime = "2026-11-30T01:40:12Z",
                    Quota3pWeeklyFraction = 0.93,
                    Quota3pWeeklyResetTime = "2026-11-25T01:34:28Z"
                };
                AgQuotaService.ReconcileQuotaWithModels(pRec, new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-argon-medium", RemainingFraction = 0.918, ResetTime = "2026-11-30T01:40:12Z" },
                    new() { ModelId = "claude-opus-5-5-medium", RemainingFraction = 1.0, ResetTime = "2026-11-23T10:54:20Z" }
                }, quotaGot: true, hasArgonGroupFound: true);
                var reconcileOk = Math.Abs((pRec.QuotaArgonWeeklyFraction ?? 0) - 0.918) < 1e-6 &&
                                  Math.Abs((pRec.Quota3pWeeklyFraction ?? 0) - 0.93) < 1e-6;

                // 7) 满额且尚未开始计时的占位 resetTime（5H=+300.5m / Weekly=+10080.5m）应显示「未开始计时」而非剩余倒计时
                var nowUtc = DateTime.UtcNow;
                var pStandby = new Models.Profile
                {
                    Email = "test-standby@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = nowUtc,
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = nowUtc.AddMinutes(300.5).ToString("O"),
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = nowUtc.AddMinutes(10080.5).ToString("O"),
                    Quota3p5hFraction = 0.96,
                    Quota3p5hResetTime = nowUtc.AddMinutes(279).ToString("O"),
                    Quota3pWeeklyFraction = 0.01,
                    Quota3pWeeklyResetTime = nowUtc.AddHours(20).ToString("O")
                };
                var expectedIdle = I18nService.T("Ag.TimerNotStarted");
                var expectedExhaustedSample = I18nService.F("Ag.TimerExhaustedTipFmt", "SPLIT_TOKEN");
                var exhaustedPrefix = expectedExhaustedSample.Split("SPLIT_TOKEN")[0];
                var standbyTimerOk = pStandby.Quota5hCountdown == expectedIdle &&
                                     pStandby.QuotaWeeklyCountdown == expectedIdle &&
                                     pStandby.Quota5hCountdownFg.IsFrozen &&
                                     pStandby.Quota5hCountdownBg.IsFrozen &&
                                     pStandby.Quota3p5hCountdown.Contains("4") &&
                                     !string.IsNullOrEmpty(pStandby.Quota3p5hCountdownTooltip) &&
                                     (pStandby.Quota3pWeeklyCountdownTooltip?.Contains(exhaustedPrefix) == true);

                // 8) 免费新号（free-tier）：loadCodeAssist 返回 free-tier/Antigravity Starter Quota，
                // 即使 retrieveUserQuotaSummary 返回 3p-5h + 3p-weekly（无 Gemini 组，由 fetchAvailableModels 补全 Gemini 周配额），
                // 也必须保持为 Starter 免费版，绝不可因 3p-5h 误判为 Google AI Pro 体验版
                var pFree3p5h = new Models.Profile
                {
                    Email = "test-free-3p5h@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = false
                };
                AgQuotaService.ParseTier(pFree3p5h, "{\"currentTier\":{\"id\":\"free-tier\",\"name\":\"Antigravity\"},\"paidTier\":{\"id\":\"free-tier\",\"name\":\"Antigravity Starter Quota\",\"description\":\"Antigravity Starter Quota\"}}");
                var jsonFree3p5h = "{\"groups\":[{\"displayName\":\"Claude and GPT models\",\"buckets\":[{\"bucketId\":\"3p-weekly\",\"window\":\"weekly\",\"remainingFraction\":1.0},{\"bucketId\":\"3p-5h\",\"window\":\"5h\",\"remainingFraction\":1.0}]}]}";
                AgQuotaService.ParseQuotaSummary(pFree3p5h, jsonFree3p5h, out var freeHasArgon);
                AgQuotaService.ReconcileQuotaWithModels(pFree3p5h, new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-medium", RemainingFraction = 1.0, ResetTime = nowUtc.AddDays(7).ToString("O") },
                    new() { ModelId = "gemini-4-argon-disabled", Disabled = true }
                }, quotaGot: true, hasArgonGroupFound: freeHasArgon);
                pFree3p5h.QuotaUpdatedAt = nowUtc;
                var freeWith3p5hOk = pFree3p5h.SubscriptionTier == "Starter" &&
                                     !pFree3p5h.IsProTier &&
                                     !pFree3p5h.IsPromoPro &&
                                     !pFree3p5h.IsPaidPro &&
                                     !pFree3p5h.IsPlus &&
                                     pFree3p5h.TierDisplay == I18nService.T("Ag.TierStarterFree") &&
                                     pFree3p5h.QuotaWeeklyFraction == 1.0 &&
                                     pFree3p5h.Quota3p5hPercentText == "100%" &&
                                     pFree3p5h.Quota3p5hCountdown == expectedIdle &&
                                     !pFree3p5h.Quota5hFraction.HasValue &&
                                     pFree3p5h.Quota5hCountdown == I18nService.T("Ag.No5hLimit");

                sb.AppendLine($"ag_tier_flapping_probe=ok;demotePrevented={demotePrevented};argonUpdated={argonUpdated};promoOk={promoOk};starterOk={starterOk};plus3pOk={plus3pOk};reconcileOk={reconcileOk};standbyTimerOk={standbyTimerOk};freeWith3p5hOk={freeWith3p5hOk}");
            }
            catch (Exception ex)
            {
                sb.AppendLine("ag_tier_flapping_probe_err=" + ex.Message);
            }

            // Antigravity Proto3 0.0 省略解析、空桶防伪装与跨端点防闪跳/防回跳回归探测
            try
            {
                var tNow = DateTime.UtcNow;

                // Test 1: Proto3 省略 remainingFraction(=0.0) 且含未来有效 resetTime 时必须解析为 0.0(0%)，绝不可默认 1.0(100%)；
                //         若 remainingFraction 与 resetTime 同时缺失则视作桶缺席，不覆盖已有活跃值
                var pProto = new Models.Profile
                {
                    Email = "proto-zero@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = true,
                    Quota3p5hFraction = 0.42,
                    Quota3p5hResetTime = tNow.AddHours(2).ToString("O")
                };
                var protoSummaryJson = "{\"groups\":[" +
                    "{\"displayName\":\"Gemini Models\",\"buckets\":[" +
                        "{\"bucketId\":\"gemini-5h\",\"window\":\"5h\",\"resetTime\":\"" + tNow.AddHours(3).ToString("O") + "\"}," +
                        "{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"resetTime\":\"" + tNow.AddDays(2).ToString("O") + "\"}" +
                    "]}," +
                    "{\"displayName\":\"Claude and GPT models\",\"buckets\":[" +
                        "{\"bucketId\":\"3p-5h\",\"window\":\"5h\"}," +
                        "{\"bucketId\":\"3p-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.50,\"resetTime\":\"" + tNow.AddDays(3).ToString("O") + "\"}" +
                    "]}" +
                "]}";
                AgQuotaService.ParseQuotaSummary(pProto, protoSummaryJson, tNow);

                var pProtoModelsHost = new Models.Profile { SubscriptionTier = "Google AI Pro" };
                var protoModelsJson = "{\"models\":{" +
                    "\"gemini-4-neon\":{\"displayName\":\"Gemini 4 Neon\",\"quotaInfo\":{\"resetTime\":\"" + tNow.AddDays(2).ToString("O") + "\"}}," +
                    "\"tab_autocomplete\":{\"displayName\":\"Tab\",\"quotaInfo\":{}}" +
                "}}";
                var parsedModels = AgQuotaService.ParseAvailableModelsJson(pProtoModelsHost, protoModelsJson, tNow, out _);
                var neonZeroModel = parsedModels.FirstOrDefault(m => m.ModelId == "gemini-4-neon");
                var tabNullModel = parsedModels.FirstOrDefault(m => m.ModelId == "tab_autocomplete");

                var pToolsProto = new Models.Profile { SubscriptionTier = "Google AI Pro" };
                var toolsProtoJson = "{\"quota\":{\"subscription_tier\":\"Google AI Pro\",\"quota_groups\":[{\"display_name\":\"Gemini Models\",\"buckets\":[{\"bucket_id\":\"gemini-weekly\",\"window\":\"weekly\",\"reset_time\":\"" + tNow.AddDays(2).ToString("O") + "\"}]}]}}";
                AgToolsService.ParseDetailJson(pToolsProto, toolsProtoJson, tNow);

                bool protoZeroOk =
                    pProto.Quota5hFraction.HasValue && Math.Abs(pProto.Quota5hFraction.Value) < 1e-6 &&
                    pProto.QuotaWeeklyFraction.HasValue && Math.Abs(pProto.QuotaWeeklyFraction.Value) < 1e-6 &&
                    pProto.Quota5hPercentText == "0%" &&
                    pProto.QuotaWeeklyPercentText == "0%" &&
                    pProto.Quota3p5hFraction.HasValue && Math.Abs(pProto.Quota3p5hFraction.Value - 0.42) < 1e-6 &&
                    neonZeroModel != null && neonZeroModel.RemainingFraction.HasValue && Math.Abs(neonZeroModel.RemainingFraction.Value) < 1e-6 &&
                    tabNullModel != null && !tabNullModel.RemainingFraction.HasValue &&
                    pToolsProto.QuotaWeeklyFraction.HasValue && Math.Abs(pToolsProto.QuotaWeeklyFraction.Value) < 1e-6;

                // Pro 账号空分数防伪装：Quota*Fraction == null 时绝不可伪装成 "100%" 或 100.0 满进度条
                var pNullPro = new Models.Profile
                {
                    Email = "null-pro@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = true
                };
                bool nullUiNoMasqueradeOk =
                    pNullPro.Quota5hPercentText == "—" &&
                    pNullPro.Quota3p5hPercentText == "—" &&
                    Math.Abs(pNullPro.Quota5hPercentValue) < 1e-6 &&
                    Math.Abs(pNullPro.Quota3p5hPercentValue) < 1e-6 &&
                    Math.Abs(pNullPro.QuotaWeeklyPercentValue) < 1e-6 &&
                    Math.Abs(pNullPro.Quota3pWeeklyPercentValue) < 1e-6;

                // Test 2 (11:27:47 线上单端毛刺复现)：prev 为 wk=0.112 @ +2d, 5h=0.968 @ +5h；
                // Summary 毛刺返回 wk=1.0 @ +7d（且漏掉 5h），而同轮 fetchAvailableModels 仍报告 0.11 -> 拒绝闪跳 100%，保持 wk≈0.11 与 5h=0.968
                var prev1127 = new Models.Profile
                {
                    Email = "glitch1127@example.com",
                    SubscriptionTier = "Google AI Pro",
                    Plan = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddSeconds(-45),
                    QuotaWeeklyFraction = 0.112,
                    QuotaWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota5hFraction = 0.968,
                    Quota5hResetTime = tNow.AddHours(5).ToString("O"),
                    Quota3pWeeklyFraction = 0.506,
                    Quota3pWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota3p5hFraction = 0.021,
                    Quota3p5hResetTime = tNow.AddHours(4).ToString("O")
                };
                var cand1127 = AgQuotaService.CloneQuotaSnapshot(prev1127);
                var glitchSummary1127 = "{\"groups\":[" +
                    "{\"displayName\":\"Gemini Models\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddDays(7).ToString("O") + "\"}]}," +
                    "{\"displayName\":\"Claude and GPT models\",\"buckets\":[{\"bucketId\":\"3p-5h\",\"window\":\"5h\",\"remainingFraction\":0.021,\"resetTime\":\"" + tNow.AddHours(4).ToString("O") + "\"},{\"bucketId\":\"3p-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.506,\"resetTime\":\"" + tNow.AddDays(2).ToString("O") + "\"}]}" +
                "]}";
                var models1127 = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 0.11, ResetTime = tNow.AddDays(2).ToString("O") },
                    new() { ModelId = "claude-opus-5-5-high", RemainingFraction = 0.02, ResetTime = tNow.AddHours(4).ToString("O") }
                };
                AgQuotaService.ParseQuotaSummary(cand1127, glitchSummary1127, out var g1127Argon, tNow);
                AgQuotaService.ReconcileQuotaWithModels(cand1127, models1127, quotaGot: true, hasArgonGroupFound: g1127Argon, nowUtcOverride: tNow);
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prev1127, cand1127, models1127, tNow);

                var directCand1127 = new Models.Profile
                {
                    Email = "glitch1127@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O"),
                    Quota5hFraction = null
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(
                    prev1127,
                    directCand1127,
                    new List<Models.AgModelQuotaInfo> { new() { ModelId = "gemini-3.5-flash-lite", RemainingFraction = 0.11 } },
                    tNow);

                bool glitch1127Ok =
                    cand1127.QuotaWeeklyFraction.HasValue && Math.Abs(cand1127.QuotaWeeklyFraction.Value - 0.11) < 0.01 &&
                    cand1127.Quota5hFraction.HasValue && Math.Abs(cand1127.Quota5hFraction.Value - 0.968) < 0.001 &&
                    cand1127.QuotaWeeklyPercentText != "100%" &&
                    cand1127.Quota5hPercentText == "97%" &&
                    directCand1127.QuotaWeeklyFraction.HasValue && Math.Abs(directCand1127.QuotaWeeklyFraction.Value - 0.11) < 0.01 &&
                    directCand1127.Quota5hFraction.HasValue && Math.Abs(directCand1127.Quota5hFraction.Value - 0.968) < 0.001;

                // Test 3 (14:04 发版滚动回跳复现)：已确认重置 wk=1.0 @ +7d, 5h=1.0 @ +5h (QuotaUpdatedAt = now - 2m)；
                // 手动刷新命中滞后 Google 副本返回 wk=0.111 @ +2d (resetTime 倒退 5 天！) -> 抑制脏读回跳，保持 1.0 @ +7d
                var prev1404 = new Models.Profile
                {
                    Email = "rollout1404@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-2),
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O"),
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = tNow.AddHours(5).ToString("O")
                };
                var laggingCand1404 = new Models.Profile
                {
                    Email = "rollout1404@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 0.111,
                    QuotaWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota5hFraction = 0.073,
                    Quota5hResetTime = tNow.AddMinutes(35).ToString("O")
                };
                var laggingModels1404 = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 0.07, ResetTime = tNow.AddMinutes(35).ToString("O") }
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prev1404, laggingCand1404, laggingModels1404, tNow);
                bool rolloutBounce1404Ok =
                    laggingCand1404.QuotaWeeklyFraction == 1.0 &&
                    laggingCand1404.QuotaWeeklyResetTime == prev1404.QuotaWeeklyResetTime &&
                    laggingCand1404.Quota5hFraction == 1.0 &&
                    laggingCand1404.Quota5hResetTime == prev1404.Quota5hResetTime;

                // Test 4: 真实提前集体重置（Summary 与 FetchModels 同步返回 1.0 @ +7d/+5h）必须立即生效
                var prevBeforeReset = new Models.Profile
                {
                    Email = "true-reset@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-1),
                    QuotaWeeklyFraction = 0.112,
                    QuotaWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota5hFraction = 0.073,
                    Quota5hResetTime = tNow.AddMinutes(35).ToString("O")
                };
                var candTrueReset = AgQuotaService.CloneQuotaSnapshot(prevBeforeReset);
                var trueResetSummary = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[" +
                    "{\"bucketId\":\"gemini-5h\",\"window\":\"5h\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddHours(5).ToString("O") + "\"}," +
                    "{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddDays(7).ToString("O") + "\"}" +
                "]}]}";
                var trueResetModels = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 1.0, ResetTime = tNow.AddDays(7).ToString("O") }
                };
                AgQuotaService.ParseQuotaSummary(candTrueReset, trueResetSummary, out var trArgon, tNow);
                AgQuotaService.ReconcileQuotaWithModels(candTrueReset, trueResetModels, quotaGot: true, hasArgonGroupFound: trArgon, nowUtcOverride: tNow);
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevBeforeReset, candTrueReset, trueResetModels, tNow);
                bool trueResetAcceptedOk =
                    candTrueReset.QuotaWeeklyFraction == 1.0 &&
                    candTrueReset.Quota5hFraction == 1.0;

                // Test 5: 重置确认后的同周期正常消耗（resetTime 保持在 ±5m 内不变，配额下降 > 8%）必须完全放行，绝不被防回跳误拦
                var candNormalBurn = new Models.Profile
                {
                    Email = "rollout1404@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 0.85,
                    QuotaWeeklyResetTime = tNow.AddDays(7).AddMinutes(1).ToString("O"),
                    Quota5hFraction = 0.72,
                    Quota5hResetTime = tNow.AddHours(5).AddMinutes(-2).ToString("O")
                };
                var burnModels = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 0.72, ResetTime = tNow.AddHours(5).AddMinutes(-2).ToString("O") }
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prev1404, candNormalBurn, burnModels, tNow);
                bool normalPostResetBurnOk =
                    candNormalBurn.QuotaWeeklyFraction.HasValue && Math.Abs(candNormalBurn.QuotaWeeklyFraction.Value - 0.85) < 1e-6 &&
                    candNormalBurn.Quota5hFraction.HasValue && Math.Abs(candNormalBurn.Quota5hFraction.Value - 0.72) < 1e-6;

                // Test 6 (Case B 30 分钟硬过期防无限锁死)：若 35 分钟前曾写入 1.0 @ (tNow-35m)+7d，即使轮询每分钟刷新使 QuotaUpdatedAt = tNow - 1m，
                // 因 (prevRst - 7d) < tNow - 30m，30 分钟保护期已严格届满，必须正常放行真实配额 0.11 @ +2d，绝不无限锁在 100%
                var prevStale35m = new Models.Profile
                {
                    Email = "expiry30m@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-1),
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddMinutes(-35).AddDays(7).ToString("O"),
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = tNow.AddMinutes(-35).AddHours(5).ToString("O")
                };
                var candAfter35m = new Models.Profile
                {
                    Email = "expiry30m@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 0.111,
                    QuotaWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota5hFraction = 0.073,
                    Quota5hResetTime = tNow.AddMinutes(35).ToString("O")
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevStale35m, candAfter35m, laggingModels1404, tNow);
                bool caseBExpiry30mOk =
                    candAfter35m.QuotaWeeklyFraction.HasValue && Math.Abs(candAfter35m.QuotaWeeklyFraction.Value - 0.111) < 1e-6 &&
                    candAfter35m.Quota5hFraction.HasValue && Math.Abs(candAfter35m.Quota5hFraction.Value - 0.073) < 1e-6;

                // Test 7 (周限 < 90% 时合法的 5h 重置绝不被误杀)：prev 为 wk=0.40 @ +3d, 5h=0.50 @ +2h；
                // Summary 返回 wk=0.40 @ +3d, 5h=1.0 @ +5h，FetchModels 返回 0.40 @ +3d（跨端点一致）-> 5h=1.0 必须正常生效
                var prevWkLow5hReset = new Models.Profile
                {
                    Email = "wklow-5hreset@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-3),
                    QuotaWeeklyFraction = 0.40,
                    QuotaWeeklyResetTime = tNow.AddDays(3).ToString("O"),
                    Quota5hFraction = 0.50,
                    Quota5hResetTime = tNow.AddHours(2).ToString("O")
                };
                var candWkLow5hReset = AgQuotaService.CloneQuotaSnapshot(prevWkLow5hReset);
                var wkLow5hResetSummary = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[" +
                    "{\"bucketId\":\"gemini-5h\",\"window\":\"5h\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddHours(5).ToString("O") + "\"}," +
                    "{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":0.40,\"resetTime\":\"" + tNow.AddDays(3).ToString("O") + "\"}" +
                "]}]}";
                var wkLowModels = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 0.40, ResetTime = tNow.AddDays(3).ToString("O") }
                };
                AgQuotaService.ParseQuotaSummary(candWkLow5hReset, wkLow5hResetSummary, out var wlArgon, tNow);
                AgQuotaService.ReconcileQuotaWithModels(candWkLow5hReset, wkLowModels, quotaGot: true, hasArgonGroupFound: wlArgon, nowUtcOverride: tNow);
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevWkLow5hReset, candWkLow5hReset, wkLowModels, tNow);
                bool legit5hResetWhileWkLowOk =
                    candWkLow5hReset.Quota5hFraction.HasValue && Math.Abs(candWkLow5hReset.Quota5hFraction.Value - 1.0) < 1e-6 &&
                    candWkLow5hReset.QuotaWeeklyFraction.HasValue && Math.Abs(candWkLow5hReset.QuotaWeeklyFraction.Value - 0.40) < 1e-6;

                // Test 8 (nezzy 14:06:59 全链路分裂发版复现)：prev 为 wk=0.112 @ +2d, 5h=0.968 @ +2h；
                // Summary 同时返回 wk=1.0 @ +7d 与 5h=1.0 @ +5h，而 FetchModels 仍为 0.11 @ +2d ->
                // 即使 Reconcile 先把 wk 拉低到 0.11，Guard 仍须识破同源分裂 Summary 并将 5h 恢复为 0.968（且标记 LastReconcilePulledStandbyDown）
                var prev1406 = new Models.Profile
                {
                    Email = "split1406@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-1),
                    QuotaWeeklyFraction = 0.112,
                    QuotaWeeklyResetTime = tNow.AddDays(2).ToString("O"),
                    Quota5hFraction = 0.968,
                    Quota5hResetTime = tNow.AddHours(2).ToString("O")
                };
                var cand1406 = AgQuotaService.CloneQuotaSnapshot(prev1406);
                var splitSummary1406 = "{\"groups\":[{\"displayName\":\"Gemini Models\",\"buckets\":[" +
                    "{\"bucketId\":\"gemini-5h\",\"window\":\"5h\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddHours(5).ToString("O") + "\"}," +
                    "{\"bucketId\":\"gemini-weekly\",\"window\":\"weekly\",\"remainingFraction\":1.0,\"resetTime\":\"" + tNow.AddDays(7).ToString("O") + "\"}" +
                "]}]}";
                var splitModels1406 = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-4-hydrogen-high", RemainingFraction = 0.11, ResetTime = tNow.AddDays(2).ToString("O") }
                };
                AgQuotaService.ParseQuotaSummary(cand1406, splitSummary1406, out var s1406Argon, tNow);
                AgQuotaService.ReconcileQuotaWithModels(cand1406, splitModels1406, quotaGot: true, hasArgonGroupFound: s1406Argon, nowUtcOverride: tNow);
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prev1406, cand1406, splitModels1406, tNow);
                bool splitRollout1406Ok =
                    cand1406.LastReconcilePulledStandbyDown &&
                    cand1406.QuotaWeeklyFraction.HasValue && Math.Abs(cand1406.QuotaWeeklyFraction.Value - 0.11) < 0.01 &&
                    cand1406.Quota5hFraction.HasValue && Math.Abs(cand1406.Quota5hFraction.Value - 0.968) < 0.001;

                // Test 9 (thunder1013k 16:12 复现：5H >= 0.90 时周限孤立跳满 @ +7d，旧 Case A 因 >= 0.90 漏防):
                // prev wk=0.596958 @ +6d, 5h=0.907813 @ +4h45m; cand 返回 wk=1.0 @ +7d 与同窗 5h=0.907813 -> 必须立即拦截并保留 0.596958
                var prevThunder1612 = new Models.Profile
                {
                    Email = "thunder1612@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-1),
                    QuotaWeeklyFraction = 0.596958,
                    QuotaWeeklyResetTime = tNow.AddDays(6).ToString("O"),
                    Quota5hFraction = 0.907813,
                    Quota5hResetTime = tNow.AddHours(4).AddMinutes(45).ToString("O")
                };
                var candThunder1612 = AgQuotaService.CloneQuotaSnapshot(prevThunder1612);
                candThunder1612.QuotaWeeklyFraction = 1.0;
                candThunder1612.QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O");
                var modelsThunder1612 = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-3-flash", RemainingFraction = 0.91, ResetTime = tNow.AddHours(4).AddMinutes(45).ToString("O") }
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevThunder1612, candThunder1612, modelsThunder1612, tNow);
                bool thunder1612RejectedOk =
                    candThunder1612.QuotaWeeklyFraction.HasValue && Math.Abs(candThunder1612.QuotaWeeklyFraction.Value - 0.596958) < 1e-6 &&
                    candThunder1612.QuotaWeeklyResetTime == prevThunder1612.QuotaWeeklyResetTime;

                // Test 10 (5H >= 0.90 时 Summary 分裂同跳 1.0，但 Models 仍处于旧 5H 窗口):
                // prev wk=0.755667 @ +6d, 5h=0.974345 @ +2h35m; Summary wk/5h 全跳 1.0, Models 仍报告 0.97 @ +2h35m -> 同步恢复制动
                var prevThunder1322Split = new Models.Profile
                {
                    Email = "thunder1322split@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-1),
                    QuotaWeeklyFraction = 0.755667,
                    QuotaWeeklyResetTime = tNow.AddDays(6).ToString("O"),
                    Quota5hFraction = 0.974345,
                    Quota5hResetTime = tNow.AddHours(2).AddMinutes(35).ToString("O")
                };
                var candThunder1322Split = AgQuotaService.CloneQuotaSnapshot(prevThunder1322Split);
                candThunder1322Split.QuotaWeeklyFraction = 1.0;
                candThunder1322Split.QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O");
                candThunder1322Split.Quota5hFraction = 1.0;
                candThunder1322Split.Quota5hResetTime = tNow.AddHours(5).ToString("O");
                var modelsThunder1322 = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-3-flash", RemainingFraction = 0.97, ResetTime = tNow.AddHours(2).AddMinutes(35).ToString("O") }
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevThunder1322Split, candThunder1322Split, modelsThunder1322, tNow);
                bool split5hAbove90RejectedOk =
                    candThunder1322Split.QuotaWeeklyFraction.HasValue && Math.Abs(candThunder1322Split.QuotaWeeklyFraction.Value - 0.755667) < 1e-6 &&
                    candThunder1322Split.Quota5hFraction.HasValue && Math.Abs(candThunder1322Split.Quota5hFraction.Value - 0.974345) < 1e-6;

                // Test 11 (Case B 分裂锁秒解：若历史已写入异常 wk=1.0 @ +7d，同时 prev5h=0.6426 且 cand5h 沿用同 5h 窗口):
                // 官服恢复 wk=0.5277 @ +6d 时不得再锁 30 分钟，首轮即刻放行恢复！
                var prevLockedSplit = new Models.Profile
                {
                    Email = "unlocksplit@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow.AddMinutes(-5),
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O"),
                    Quota5hFraction = 0.642575,
                    Quota5hResetTime = tNow.AddHours(4).AddMinutes(30).ToString("O")
                };
                var candRecoveredReal = new Models.Profile
                {
                    Email = "unlocksplit@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaWeeklyFraction = 0.527651,
                    QuotaWeeklyResetTime = tNow.AddDays(6).ToString("O"),
                    Quota5hFraction = 0.630520,
                    Quota5hResetTime = tNow.AddHours(4).AddMinutes(30).ToString("O")
                };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(prevLockedSplit, candRecoveredReal, null, tNow);
                bool caseBSplitUnlockOk =
                    candRecoveredReal.QuotaWeeklyFraction.HasValue && Math.Abs(candRecoveredReal.QuotaWeeklyFraction.Value - 0.527651) < 1e-6;

                // Test 12 (Case B 连贯回退逃生通道 + 未计划重置二次确认识别):
                // 模拟“官服短暂双双跳 1.0（例如免费 Pro 切换），2 分钟后连续 3 次轮询一致返回 0.56 @ +6d & 0.77 @ +4h” -> 第 3 轮自动解锁恢复
                var streakPrev = new Models.Profile
                {
                    Email = "streak@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    QuotaUpdatedAt = tNow,
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O"),
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = tNow.AddHours(5).ToString("O")
                };
                string stableOldWkRst = tNow.AddDays(6).ToString("O");
                string stableOld5hRst = tNow.AddHours(4).ToString("O");
                var p1Cand = new Models.Profile { QuotaWeeklyFraction = 0.56, QuotaWeeklyResetTime = stableOldWkRst, Quota5hFraction = 0.77, Quota5hResetTime = stableOld5hRst };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(streakPrev, p1Cand, null, tNow.AddSeconds(10));
                bool p1Suppressed = p1Cand.QuotaWeeklyFraction == 1.0 && p1Cand.GeminiRollbackStrikeCount == 1;

                p1Cand.QuotaUpdatedAt = tNow.AddMinutes(1);
                var p2Cand = new Models.Profile { QuotaWeeklyFraction = 0.56, QuotaWeeklyResetTime = stableOldWkRst, Quota5hFraction = 0.77, Quota5hResetTime = stableOld5hRst };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(p1Cand, p2Cand, null, tNow.AddMinutes(1));
                bool p2Suppressed = p2Cand.QuotaWeeklyFraction == 1.0 && p2Cand.GeminiRollbackStrikeCount == 2;

                p2Cand.QuotaUpdatedAt = tNow.AddMinutes(2).AddSeconds(20);
                var p3Cand = new Models.Profile { QuotaWeeklyFraction = 0.56, QuotaWeeklyResetTime = stableOldWkRst, Quota5hFraction = 0.77, Quota5hResetTime = stableOld5hRst };
                AgQuotaService.ApplyAntiGlitchAndRolloutGuard(p2Cand, p3Cand, null, tNow.AddMinutes(2).AddSeconds(20));
                bool p3Unlocked = p3Cand.QuotaWeeklyFraction.HasValue && Math.Abs(p3Cand.QuotaWeeklyFraction.Value - 0.56) < 1e-6 &&
                                  p3Cand.Quota5hFraction.HasValue && Math.Abs(p3Cand.Quota5hFraction.Value - 0.77) < 1e-6 &&
                                  p3Cand.GeminiRollbackStrikeCount == 0;

                // 空闲 5H=1.0 时若 weekly 未计划跳 1.0 @ +7d（Models 无 weekly 重置），必须触发二次确认；而真实双端确认重置不触发
                var idlePrev = new Models.Profile
                {
                    QuotaWeeklyFraction = 0.60,
                    QuotaWeeklyResetTime = tNow.AddDays(5).ToString("O"),
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = tNow.AddHours(5).ToString("O")
                };
                var idleJumpCand = new Models.Profile
                {
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = tNow.AddDays(7).ToString("O"),
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = tNow.AddHours(5).ToString("O")
                };
                var idle5hOnlyModels = new List<Models.AgModelQuotaInfo>
                {
                    new() { ModelId = "gemini-3-flash", RemainingFraction = 1.0, ResetTime = tNow.AddHours(5).ToString("O") }
                };
                bool unconfirmedDetectedOk =
                    AgQuotaService.HasUnconfirmedPrematureResetJump(idlePrev, idleJumpCand, idle5hOnlyModels, tNow) &&
                    !AgQuotaService.HasUnconfirmedPrematureResetJump(prevBeforeReset, candTrueReset, trueResetModels, tNow) &&
                    !AgQuotaService.HasUnconfirmedPrematureResetJump(prevWkLow5hReset, candWkLow5hReset, wkLowModels, tNow);

                sb.AppendLine($"ag_quota_antiglitch_probe=ok;protoZeroOk={protoZeroOk};nullUiNoMasqueradeOk={nullUiNoMasqueradeOk};glitch1127Ok={glitch1127Ok};rolloutBounce1404Ok={rolloutBounce1404Ok};trueResetAcceptedOk={trueResetAcceptedOk};normalPostResetBurnOk={normalPostResetBurnOk};caseBExpiry30mOk={caseBExpiry30mOk};legit5hResetWhileWkLowOk={legit5hResetWhileWkLowOk};splitRollout1406Ok={splitRollout1406Ok};thunder1612RejectedOk={thunder1612RejectedOk};split5hAbove90RejectedOk={split5hAbove90RejectedOk};caseBSplitUnlockOk={caseBSplitUnlockOk};streakEscapeOk={p1Suppressed && p2Suppressed && p3Unlocked};unconfirmedDetectedOk={unconfirmedDetectedOk}");
            }
            catch (Exception ex)
            {
                sb.AppendLine("ag_quota_antiglitch_probe_err=" + ex.Message);
            }

            // Claude 安全关闭与精准进程识别探测
            try
            {
                var desktopMsixOk = ClaudeProcess.IsClaudeDesktopPath(@"C:\Program Files\WindowsApps\Claude_2.42304.2.0_x64__pzs8sxrjxfjjc\Claude.exe");
                var desktopWin32Ok = ClaudeProcess.IsClaudeDesktopPath(@"C:\Users\test\AppData\Local\AnthropicClaude\Claude.exe");
                var cliNotDesktop = !ClaudeProcess.IsClaudeDesktopPath(@"C:\Users\test\.local\bin\claude.exe");

                var cliExeOk = ClaudeCliProcess.IsClaudeCliRootProcess(new ClaudeCliProcess.ProcessItem
                {
                    Name = "claude.exe",
                    ExePath = @"C:\Users\test\.local\bin\claude.exe",
                    CommandLine = "claude"
                });
                var desktopNotCli = !ClaudeCliProcess.IsClaudeCliRootProcess(new ClaudeCliProcess.ProcessItem
                {
                    Name = "claude.exe",
                    ExePath = @"C:\Program Files\WindowsApps\Claude_2.42304.2.0_x64__pzs8sxrjxfjjc\Claude.exe",
                    CommandLine = "claude.exe"
                });
                var cliNodeOk = ClaudeCliProcess.IsClaudeCliRootProcess(new ClaudeCliProcess.ProcessItem
                {
                    Name = "node.exe",
                    ExePath = @"C:\Program Files\nodejs\node.exe",
                    CommandLine = "node C:\\Users\\test\\node_modules\\@anthropic-ai\\claude-code\\bin\\claude.js"
                });
                var regularNodeNotCli = !ClaudeCliProcess.IsClaudeCliRootProcess(new ClaudeCliProcess.ProcessItem
                {
                    Name = "node.exe",
                    ExePath = @"C:\Program Files\nodejs\node.exe",
                    CommandLine = "node server.js"
                });

                var i18nCliBtn = I18nService.T("Claude.StopProcessBtn");
                var i18nDesktopBtn = I18nService.T("Desktop.StopProcessBtn");
                var i18nOk = !string.IsNullOrWhiteSpace(i18nCliBtn) && !string.IsNullOrWhiteSpace(i18nDesktopBtn);

                var snapshot = ClaudeCliProcess.GetProcessSnapshot();
                var snapshotOk = snapshot != null;

                sb.AppendLine($"claude_safe_stop_probe=ok;desktopPathOk={desktopMsixOk && desktopWin32Ok && cliNotDesktop};cliMatchOk={cliExeOk && desktopNotCli};cliNodeOk={cliNodeOk && regularNodeNotCli};i18nOk={i18nOk};snapshotOk={snapshotOk}");
            }
            catch (Exception ex)
            {
                sb.AppendLine("claude_safe_stop_probe_err=" + ex.Message);
            }

            // 用量统计精准校准与去重探针（完全在沙盒 APISWITCH_HOME + APISWITCH_APPDATA 内运行，零污染真实库）
            var prevAppData = Environment.GetEnvironmentVariable("APISWITCH_APPDATA");
            try
            {
                var usageAppData = Path.Combine(sandbox, "appdata");
                Directory.CreateDirectory(usageAppData);
                Environment.SetEnvironmentVariable("APISWITCH_APPDATA", usageAppData);
                AppSettingsService.Reload();
                UsageScanner.Reset();

                // 1) source_id 幂等合并：代理先记 + 扫描后补，合并为 1 条并保留高优字段
                var now = DateTime.Now;
                UsageStorage.RecordUsage(UsageStorage.AgentCodex, "relay-1", "MyRelay", "gpt-test",
                    100, 20, now, cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 2000, ttftMs: 350, sourceId: "codex:resp_merge_1");
                UsageStorage.RecordUsage(UsageStorage.AgentCodex, "custom", "Codex", "",
                    120, 30, now, cacheReadTokens: 80, cacheWriteTokens: 0, durationMs: 2100, ttftMs: 1800, sourceId: "codex:resp_merge_1");

                // 2) Claude Code 多内容块 + 跨文件去重 + 缓存计入 + stats-cache 补历史 + 忽略 synthetic
                var claudeProj = Path.Combine(home, ".claude", "projects", "proj-a");
                Directory.CreateDirectory(claudeProj);
                var tsStr = now.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                var claudeLines = string.Join("\n", new[]
                {
                    "{\"type\":\"assistant\",\"timestamp\":\"" + tsStr + "\",\"message\":{\"id\":\"msg_blk_1\",\"model\":\"claude-opus-5\",\"usage\":{\"input_tokens\":26,\"cache_read_input_tokens\":98000,\"cache_creation_input_tokens\":2000,\"output_tokens\":100,\"inference_geo\":\"global\"}}}",
                    "{\"type\":\"assistant\",\"timestamp\":\"" + tsStr + "\",\"message\":{\"id\":\"msg_blk_1\",\"model\":\"claude-opus-5\",\"usage\":{\"input_tokens\":26,\"cache_read_input_tokens\":98000,\"cache_creation_input_tokens\":2000,\"output_tokens\":500,\"inference_geo\":\"global\"}}}",
                    "{\"type\":\"assistant\",\"timestamp\":\"" + tsStr + "\",\"message\":{\"id\":\"msg_blk_1\",\"model\":\"claude-opus-5\",\"usage\":{\"input_tokens\":26,\"cache_read_input_tokens\":98000,\"cache_creation_input_tokens\":2000,\"output_tokens\":500,\"inference_geo\":\"global\"}}}",
                    "{\"type\":\"assistant\",\"timestamp\":\"" + tsStr + "\",\"message\":{\"id\":\"msg_syn\",\"model\":\"<synthetic>\",\"usage\":{\"input_tokens\":10,\"output_tokens\":10}}}"
                });
                File.WriteAllText(Path.Combine(claudeProj, "sess1.jsonl"), claudeLines);
                File.WriteAllText(Path.Combine(claudeProj, "sess2.jsonl"), claudeLines);

                var todayStr = now.ToString("yyyy-MM-dd");
                File.WriteAllText(Path.Combine(home, ".claude", "stats-cache.json"),
                    "{\"version\":4,\"dailyModelTokens\":[" +
                    "{\"date\":\"" + todayStr + "\",\"tokensByModel\":{\"claude-opus-5\":999999}}," +
                    "{\"date\":\"2026-06-15\",\"tokensByModel\":{\"claude-opus-4-7\":1000}}" +
                    "],\"modelUsage\":{\"claude-opus-4-7\":{\"inputTokens\":100,\"outputTokens\":900,\"cacheReadInputTokens\":9000,\"cacheCreationInputTokens\":1000}}}");

                // 3) Pi 缓存总输入对齐 totalTokens - outTok
                var piDir = Path.Combine(home, ".pi", "agent", "sessions", "p1");
                Directory.CreateDirectory(piDir);
                File.WriteAllText(Path.Combine(piDir, "s1.jsonl"),
                    "{\"type\":\"message\",\"id\":\"pi_1\",\"timestamp\":\"" + tsStr + "\",\"message\":{\"role\":\"assistant\",\"model\":\"kimi-k3\",\"provider\":\"StepFun\",\"usage\":{\"input\":1000,\"output\":200,\"reasoning\":50,\"cacheRead\":4000,\"cacheWrite\":500,\"totalTokens\":5700}}}");

                // 4) OpenCode 缓存 + 推理输出 + 历史建库
                var ocDir = Path.Combine(home, ".local", "share", "opencode");
                Directory.CreateDirectory(ocDir);
                var ocDbPath = Path.Combine(ocDir, "opencode.db");
                using (var ocConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={ocDbPath}"))
                {
                    ocConn.Open();
                    using var c = ocConn.CreateCommand();
                    c.CommandText = "CREATE TABLE message (id TEXT PRIMARY KEY, session_id TEXT, time_created INTEGER, data TEXT);" +
                        "INSERT INTO message VALUES ('oc_1', 'ses1', " + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ", " +
                        "'{\"role\":\"assistant\",\"modelID\":\"ds-v4\",\"providerID\":\"opencode\",\"tokens\":{\"total\":10140,\"input\":800,\"output\":100,\"reasoning\":40,\"cache\":{\"read\":9000,\"write\":200}}}');";
                    c.ExecuteNonQuery();
                }

                // 5) Codex archived .jsonl.zst 解压 + session_meta / turn_context 解析
                var codexArch = Path.Combine(home, ".codex", "archived_sessions");
                Directory.CreateDirectory(codexArch);
                var codexJsonl = string.Join("\n", new[]
                {
                    "{\"timestamp\":\"" + tsStr + "\",\"type\":\"session_meta\",\"payload\":{\"id\":\"thr_1\",\"model_provider\":\"myprov\"}}",
                    "{\"timestamp\":\"" + tsStr + "\",\"type\":\"turn_context\",\"payload\":{\"model\":\"gpt-6-test\"}}",
                    "{\"timestamp\":\"" + tsStr + "\",\"type\":\"token_usage_record\",\"payload\":{\"response_id\":\"resp_zst_1\",\"usage\":{\"input_tokens\":5000,\"cached_input_tokens\":4000,\"cache_write_input_tokens\":0,\"output_tokens\":150}}}"
                });
                using (var fsZ = File.Create(Path.Combine(codexArch, "rollout-arch.jsonl.zst")))
                using (var csZ = new ZstdSharp.CompressionStream(fsZ))
                using (var swZ = new StreamWriter(csZ))
                {
                    swZ.Write(codexJsonl);
                }

                // 6) Gemini CLI .jsonl 同 ID 去重
                var gemDir = Path.Combine(home, ".gemini", "tmp", "p1", "chats");
                Directory.CreateDirectory(gemDir);
                var gemLines = string.Join("\n", new[]
                {
                    "{\"id\":\"gem_1\",\"timestamp\":\"" + tsStr + "\",\"type\":\"gemini\",\"model\":\"gemini-3-flash\",\"tokens\":{\"input\":12000,\"output\":80,\"cached\":8000,\"thoughts\":20,\"total\":12100}}",
                    "{\"id\":\"gem_1\",\"timestamp\":\"" + tsStr + "\",\"type\":\"gemini\",\"model\":\"gemini-3-flash\",\"tokens\":{\"input\":12000,\"output\":80,\"cached\":8000,\"thoughts\":20,\"total\":12100}}"
                });
                File.WriteAllText(Path.Combine(gemDir, "session-2026-11-16T10-00-gem1.jsonl"), gemLines);

                // 7) DSH 新版 session.v4.jsonl.zstd（含 assistant/message + assistant/attempt）与 session_projcache/sessions/*.json
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var dshSessDir = Path.Combine(home, ".dsh", "sessions", "--proj--", "session-dsh-v4");
                Directory.CreateDirectory(dshSessDir);
                var dshProjSessionsDir = Path.Combine(home, ".dsh", "storages", "session_projcache", "sessions");
                Directory.CreateDirectory(dshProjSessionsDir);
                var dshLines = string.Join("\n", new[]
                {
                    "{\"type\":\"session\",\"version\":4,\"id\":\"session-dsh-v4\",\"createdAt\":" + (nowMs - 5000) + "}",
                    "{\"type\":\"step/start\",\"seq\":1,\"time\":" + (nowMs - 4000) + ",\"data\":{\"turn\":1,\"step\":1}}",
                    "{\"type\":\"assistant/message\",\"seq\":2,\"time\":" + (nowMs - 1000) + ",\"data\":{\"turn\":1,\"step\":1,\"usage\":{\"inputTokens\":1000,\"outputTokens\":200,\"cacheReadTokens\":3000},\"stream\":[{\"type\":\"chunk\",\"time\":" + (nowMs - 3000) + ",\"chunk\":{\"type\":\"block-start\",\"index\":0}},{\"type\":\"chunk\",\"time\":" + (nowMs - 1000) + ",\"chunk\":{\"type\":\"finish\",\"replayState\":{\"response\":{\"provider\":\"tianyou\",\"model\":\"deepseek-v4.1-flash\"}}}}]}}",
                    "{\"type\":\"assistant/attempt\",\"seq\":3,\"time\":" + (nowMs - 500) + ",\"data\":{\"turn\":1,\"step\":2,\"stream\":[{\"type\":\"chunk\",\"time\":" + (nowMs - 500) + ",\"chunk\":{\"type\":\"usage\",\"usage\":{\"inputTokens\":500,\"outputTokens\":50}}}]}}"
                });
                using (var fsD = File.Create(Path.Combine(dshSessDir, "session.v4.jsonl.zstd")))
                using (var csD = new ZstdSharp.CompressionStream(fsD))
                using (var swD = new StreamWriter(csD))
                {
                    swD.Write(dshLines);
                }
                // 同会话即使同时存在 session_projcache/sessions/*.json 也不得重复计数
                File.WriteAllText(Path.Combine(dshProjSessionsDir, "session-dsh-v4.json"),
                    "{\"version\":7,\"record\":{\"rows\":{\"modelSelection\":{\"val\":{\"lastUsed\":{\"provider\":\"tianyou\",\"model\":\"deepseek-v4.1-flash\"}}},\"sessionListMetadata\":{\"val\":{\"lastPromptAt\":" + nowMs + "}},\"tokenUsage\":{\"val\":{\"totals\":{\"uncachedInputTokens\":1500,\"outputTokens\":250,\"cacheReadTokens\":3000,\"cacheWriteTokens\":0},\"last\":{\"turn\":1,\"step\":2}}}}}}");
                // 仅存在于 session_projcache/sessions/*.json 的会话应由兜底通道补采
                File.WriteAllText(Path.Combine(dshProjSessionsDir, "session-dsh-fallback.json"),
                    "{\"version\":7,\"record\":{\"rows\":{\"modelSelection\":{\"val\":{\"lastUsed\":{\"provider\":\"liwan\",\"model\":\"glm-test\"}}},\"sessionListMetadata\":{\"val\":{\"lastPromptAt\":" + nowMs + "}},\"tokenUsage\":{\"val\":{\"totals\":{\"uncachedInputTokens\":400,\"outputTokens\":60,\"cacheReadTokens\":600,\"cacheWriteTokens\":0},\"last\":{\"turn\":2,\"step\":1}}}}}}");

                // 8) Antigravity brain/transcript.jsonl + transcript_full.jsonl 去重 + 台账模型映射/时间线夹逼补齐 + quota_snapshots 区间查询
                var agLogsDir = Path.Combine(home, ".gemini", "antigravity", "brain", "conv-ag-1", ".system_generated", "logs");
                Directory.CreateDirectory(agLogsDir);
                var tsAg0 = now.AddMinutes(-8).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
                var tsAgMid = now.AddMinutes(-5).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
                var tsAgMidDone = now.AddMinutes(-4).AddSeconds(-48).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
                var tsAg1 = now.AddMinutes(-2).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
                var tsAg1Next = now.AddMinutes(-1).AddSeconds(-52).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
                var agLines = string.Join("\n", new[]
                {
                    "{\"step_index\":1,\"type\":\"USER_INPUT\",\"status\":\"DONE\",\"created_at\":\"" + tsAg0 + "\"}",
                    "{\"step_index\":2,\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + tsAg0 + "\",\"input_tokens\":2000,\"cache_read_tokens\":8000,\"output_tokens\":300}",
                    "{\"step_index\":3,\"type\":\"CHECKPOINT\",\"status\":\"DONE\",\"created_at\":\"" + tsAgMid + "\",\"input_tokens\":100,\"cache_read_tokens\":400,\"output_tokens\":50}",
                    "{\"step_index\":4,\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + tsAg1 + "\",\"input_tokens\":500,\"cache_read_tokens\":1000,\"output_tokens\":120}",
                    "{\"step_index\":5,\"type\":\"GENERIC\",\"status\":\"DONE\",\"created_at\":\"" + tsAg1Next + "\"}"
                }) + "\n";
                File.WriteAllText(Path.Combine(agLogsDir, "transcript.jsonl"), agLines);
                File.WriteAllText(Path.Combine(agLogsDir, "transcript_full.jsonl"), agLines);
                UsageStorage.RecordQuotaSnapshot("ag@test.com", "gemini-5h", 0.72, now.AddHours(4));
                UsageStorage.RecordQuotaSnapshot("ag@test.com", "gemini-weekly", 0.91, now.AddDays(5));

                // 先跑一次 ScanAll()（此时无 pricing_ledger_v1.json，Antigravity 记录暂为空模型），
                // 随后写入 pricing_ledger_v1.json（有意只含 step2 与 step4，漏掉 step3）并跑第二次 ScanAll() 验证：
                // 1) 已有记录仅原地补齐模型（总请求数/Token 不重复累加）；
                // 2) 前后同模型时间线夹逼把漏记的 step3 也正确补齐为 gemini-4-hydrogen。
                UsageScanner.ScanAll();
                var ledgerJson = "{" +
                    "\"version\":\"1.0.0\"," +
                    "\"calls\":{" +
                    "\"c1\":{\"callId\":\"c1\",\"cascadeId\":\"conv-ag-1\",\"model\":\"Gemini 4 Hydrogen (XHigh)\",\"modelKey\":null,\"inputTokens\":2000,\"cacheReadTokens\":8000,\"outputTokens\":300,\"timestamp\":" + (nowMs - 480000) + "}," +
                    "\"c2\":{\"callId\":\"c2\",\"cascadeId\":\"conv-ag-1\",\"model\":\"Gemini 4 Hydrogen (Medium)\",\"modelKey\":null,\"inputTokens\":500,\"cacheReadTokens\":1000,\"outputTokens\":120,\"timestamp\":" + (nowMs - 120000) + "}" +
                    "}}";
                File.WriteAllText(Path.Combine(home, ".gemini", "antigravity", "pricing_ledger_v1.json"), ledgerJson);
                UsageScanner.ScanAll();
                // 8b) Antigravity conversations/<cid>.db（f21 显示名 / f20.model_enum / 跳过超大 f3）异步补齐验证
                var agDbConvLogs = Path.Combine(home, ".gemini", "antigravity", "brain", "conv-ag-db", ".system_generated", "logs");
                Directory.CreateDirectory(agDbConvLogs);
                File.WriteAllText(Path.Combine(agDbConvLogs, "transcript.jsonl"), string.Join("\n", new[]
                {
                    "{\"step_index\":2,\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + tsAg0 + "\",\"input_tokens\":600,\"cache_read_tokens\":1400,\"output_tokens\":80}",
                    "{\"step_index\":4,\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"created_at\":\"" + tsAg1 + "\",\"input_tokens\":700,\"cache_read_tokens\":2300,\"output_tokens\":90}"
                }) + "\n");
                // 先扫一次（此时 conv-ag-db.db 尚未落盘，两条暂时为空模型）
                UsageScanner.ScanAll();

                byte[] PbFieldVarint(int fn, ulong v)
                {
                    using var ms = new MemoryStream();
                    void WriteVar(ulong x) { while (x >= 0x80) { ms.WriteByte((byte)((x & 0x7F) | 0x80)); x >>= 7; } ms.WriteByte((byte)x); }
                    WriteVar((ulong)((fn << 3) | 0));
                    WriteVar(v);
                    return ms.ToArray();
                }
                byte[] PbFieldBytes(int fn, byte[] payload)
                {
                    using var ms = new MemoryStream();
                    void WriteVar(ulong x) { while (x >= 0x80) { ms.WriteByte((byte)((x & 0x7F) | 0x80)); x >>= 7; } ms.WriteByte((byte)x); }
                    WriteVar((ulong)((fn << 3) | 2));
                    WriteVar((ulong)payload.Length);
                    ms.Write(payload, 0, payload.Length);
                    return ms.ToArray();
                }
                byte[] PbConcat(params byte[][] parts)
                {
                    using var ms = new MemoryStream();
                    foreach (var p in parts) ms.Write(p, 0, p.Length);
                    return ms.ToArray();
                }

                var agConvsDir = Path.Combine(home, ".gemini", "antigravity", "conversations");
                Directory.CreateDirectory(agConvsDir);
                var agDbPath = Path.Combine(agConvsDir, "conv-ag-db.db");
                using (var agConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={agDbPath};Pooling=False"))
                {
                    agConn.Open();
                    using var c = agConn.CreateCommand();
                    c.CommandText = @"
PRAGMA journal_mode=WAL;
CREATE TABLE steps (idx integer PRIMARY KEY, step_type integer NOT NULL DEFAULT 0, metadata blob);
CREATE TABLE gen_metadata (idx integer PRIMARY KEY, data blob, size integer NOT NULL DEFAULT 0);";
                    c.ExecuteNonQuery();

                    void InsertStep(long sIdx, long gIdx)
                    {
                        var meta = PbFieldBytes(20, PbConcat(PbFieldVarint(2, (ulong)sIdx), PbFieldVarint(3, (ulong)gIdx)));
                        using var ic = agConn.CreateCommand();
                        ic.CommandText = "INSERT INTO steps(idx, step_type, metadata) VALUES ($i, 15, $m);";
                        ic.Parameters.AddWithValue("$i", sIdx);
                        ic.Parameters.AddWithValue("$m", meta);
                        ic.ExecuteNonQuery();
                    }
                    void InsertGen(long gIdx, string? enumId, string? f21, string? f19, int bigPayloadBytes)
                    {
                        var f1Parts = new List<byte[]>();
                        if (!string.IsNullOrEmpty(f19)) f1Parts.Add(PbFieldBytes(19, System.Text.Encoding.UTF8.GetBytes(f19)));
                        if (!string.IsNullOrEmpty(enumId))
                            f1Parts.Add(PbFieldBytes(20, PbConcat(
                                PbFieldBytes(1, "model_enum"u8.ToArray()),
                                PbFieldBytes(2, System.Text.Encoding.UTF8.GetBytes(enumId)))));
                        if (!string.IsNullOrEmpty(f21)) f1Parts.Add(PbFieldBytes(21, System.Text.Encoding.UTF8.GetBytes(f21)));
                        var topParts = new List<byte[]>();
                        if (bigPayloadBytes > 0) topParts.Add(PbFieldBytes(3, new byte[bigPayloadBytes]));
                        topParts.Add(PbFieldBytes(1, PbConcat(f1Parts.ToArray())));
                        var data = PbConcat(topParts.ToArray());
                        using var ig = agConn.CreateCommand();
                        ig.CommandText = "INSERT INTO gen_metadata(idx, data, size) VALUES ($i, $d, $sz);";
                        ig.Parameters.AddWithValue("$i", gIdx);
                        ig.Parameters.AddWithValue("$d", data);
                        ig.Parameters.AddWithValue("$sz", data.Length);
                        ig.ExecuteNonQuery();
                    }
                    InsertStep(2, 101);
                    InsertStep(4, 102);
                    // 101 有超大 f3 且 f19 为混淆 worker 串，必须优先按 f21 解析出 gemini-4-argon
                    InsertGen(101, "MODEL_PLACEHOLDER_M668", "Orchestrator (Argon)", "gemini-flash-worker-agy", 8192);
                    // 102 无 f21 也无 f19，仅靠 model_enum 解析出 gemini-3.8-flash
                    InsertGen(102, "MODEL_PLACEHOLDER_M318", null, null, 0);
                }

                // 重新写入刚才预埋的代理+扫描混合记录，同时驱动 conv-ag-db.db 事后延迟补齐
                UsageStorage.RecordUsage(UsageStorage.AgentCodex, "relay-1", "MyRelay", "gpt-test",
                    100, 20, now, cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 2000, ttftMs: 350, sourceId: "codex:resp_merge_1");
                UsageStorage.RecordUsage(UsageStorage.AgentCodex, "custom", "Codex", "",
                    120, 30, now, cacheReadTokens: 80, cacheWriteTokens: 0, durationMs: 2100, ttftMs: 1800, sourceId: "codex:resp_merge_1");
                UsageScanner.ScanAll();

                var allFrom = 0L;
                var allTo = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
                var byAgent = UsageStorage.GetAgentTotals(allFrom, allTo).ToDictionary(x => x.Agent, x => x);

                bool codexOk = byAgent.TryGetValue(UsageStorage.AgentCodex, out var agCodex)
                    && agCodex.Requests == 2 && agCodex.InTokens == 5120 && agCodex.OutTokens == 180;
                bool claudeOk = byAgent.TryGetValue(UsageStorage.AgentClaudeCli, out var agClaude)
                    && agClaude.Requests == 2 && agClaude.InTokens == (100026 + 10100) && agClaude.OutTokens == (500 + 900);
                bool piOk = byAgent.TryGetValue(UsageStorage.AgentPi, out var agPi)
                    && agPi.Requests == 1 && agPi.InTokens == 5500 && agPi.OutTokens == 200;
                bool ocOk = byAgent.TryGetValue(UsageStorage.AgentOpenCode, out var agOc)
                    && agOc.Requests == 1 && agOc.InTokens == 10000 && agOc.OutTokens == 140;
                bool gemOk = byAgent.TryGetValue(UsageStorage.AgentGeminiCli, out var agGem)
                    && agGem.Requests == 1 && agGem.InTokens == 12000 && agGem.OutTokens == 100;
                bool dshOk = byAgent.TryGetValue(UsageStorage.AgentDsh, out var agDsh)
                    && agDsh.Requests == 3 && agDsh.InTokens == (4000 + 500 + 1000) && agDsh.OutTokens == 310;
                var qSnaps = UsageStorage.GetQuotaSnapshotsRange(allFrom, allTo);
                var agRecentList = UsageStorage.GetRecentEvents(allFrom, allTo, 50)
                    .Where(e => e.Agent == UsageStorage.AgentAntigravity)
                    .ToList();
                var agLedgerList = agRecentList.Where(e => e.Model == "gemini-4-hydrogen").ToList();
                var agStep4 = agLedgerList.FirstOrDefault(e => e.OutTokens == 120);
                var agStep2 = agLedgerList.FirstOrDefault(e => e.OutTokens == 300);
                bool agOk = byAgent.TryGetValue(UsageStorage.AgentAntigravity, out var agAg)
                    && agAg.Requests == 5 && agAg.InTokens == 17000 && agAg.OutTokens == 640
                    && agLedgerList.Count == 3
                    && agStep2 != null && agStep2.TtftMs > 0
                    && agStep4 != null && agStep4.DurationMs == 8000
                    && qSnaps.Count(q => q.AccountEmail == "ag@test.com") == 2;
                bool agDbOk = agRecentList.Count == 5
                    && agRecentList.Any(e => e.Model == "gemini-4-argon" && e.InTokens == 2000 && e.OutTokens == 80)
                    && agRecentList.Any(e => e.Model == "gemini-3.8-flash" && e.InTokens == 3000 && e.OutTokens == 90);

                var evMerge = UsageStorage.GetRecentEvents(allFrom, allTo, 50)
                    .FirstOrDefault(e => e.Agent == UsageStorage.AgentCodex && e.Model == "gpt-test");
                bool mergeOk = evMerge != null && evMerge.ProviderId == "relay-1" && evMerge.TtftMs == 350;

                // StepCode message.model + 跨重启增量 Seek 自愈回归验证
                var stepDir = Path.Combine(home, ".stepcode", "agent", "sessions", "demo");
                Directory.CreateDirectory(stepDir);
                var stepFile = Path.Combine(stepDir, "2026-11-26_test.jsonl");
                File.WriteAllText(stepFile,
                    "{\"type\":\"session\",\"id\":\"s1\",\"timestamp\":\"2026-11-26T01:00:00Z\"}\n" +
                    "{\"type\":\"model_change\",\"id\":\"m1\",\"modelId\":\"step-5-preview\",\"provider\":\"step\"}\n" +
                    "{\"type\":\"message\",\"id\":\"msg-1\",\"timestamp\":\"2026-11-26T01:00:02Z\",\"message\":{\"role\":\"assistant\",\"provider\":\"step\",\"model\":\"step-5-preview\",\"usage\":{\"input\":100,\"output\":20,\"cacheRead\":50,\"cacheWrite\":0,\"totalTokens\":170}}}\n");
                UsageScanner.ScanAll();
                File.AppendAllText(stepFile,
                    "{\"type\":\"message\",\"id\":\"msg-2\",\"timestamp\":\"2026-11-26T01:00:05Z\",\"message\":{\"role\":\"assistant\",\"provider\":\"step\",\"model\":\"step-5-preview\",\"usage\":{\"input\":120,\"output\":30,\"cacheRead\":80,\"cacheWrite\":0,\"totalTokens\":230}}}\n");
                UsageScanner.ScanAll();
                var stepEvs = UsageStorage.GetRecentEvents(allFrom, allTo, 50)
                    .Where(e => e.Agent == UsageStorage.AgentStepCode).ToList();
                bool stepModelOk = stepEvs.Count == 2 && stepEvs.All(e => e.Model == "step-5-preview");

                // Antigravity 可用模型下拉目录过滤、思考强度合并与刷新保持断言
                var pCatalog = new Models.Profile
                {
                    Email = "catalog@example.com",
                    ModelQuotas = new List<Models.AgModelQuotaInfo>
                    {
                        new()
                        {
                            ModelId = "gemini-4-neon-low",
                            IsPickerVisible = true,
                            PickerOrder = 0,
                            GroupKey = "gemini-4-neon",
                            GroupDisplayName = "Gemini 4 Neon",
                            ThinkingDisplayName = "Low",
                            SupportsThinking = true,
                            MaxTokens = 1048576
                        },
                        new()
                        {
                            ModelId = "gemini-4-neon-xhigh",
                            IsPickerVisible = true,
                            PickerOrder = 3,
                            GroupKey = "gemini-4-neon",
                            GroupDisplayName = "Gemini 4 Neon",
                            ThinkingDisplayName = "XHigh",
                            SupportsThinking = true,
                            MaxTokens = 1048576
                        },
                        new()
                        {
                            ModelId = "claude-opus-5-5-high",
                            IsPickerVisible = true,
                            PickerOrder = 4,
                            GroupKey = "claude-opus-5-5",
                            GroupDisplayName = "Claude Opus 5.5",
                            ThinkingDisplayName = "High",
                            SupportsThinking = true,
                            MaxTokens = 200000
                        },
                        new() { ModelId = "gemini-3.5-flash-lite", IsPickerVisible = false },
                        new() { ModelId = "gemini-4-argon-disabled", IsPickerVisible = true, PickerOrder = 5, Disabled = true }
                    }
                };
                pCatalog.IsModelsExpanded = true;
                var pCatalogRefreshed = new Models.Profile
                {
                    Email = "catalog@example.com",
                    ModelQuotas = pCatalog.ModelQuotas
                };
                pCatalog.UpdateFrom(pCatalogRefreshed);
                bool modelDrawerOk = pCatalog.AvailableModelCount == 2 &&
                                     pCatalog.MergedAvailableModels.Count == 2 &&
                                     pCatalog.MergedAvailableModels[0].DisplayTitle == "Gemini 4 Neon" &&
                                     pCatalog.MergedAvailableModels[0].LevelsBadge == "Low–XHigh" &&
                                     pCatalog.MergedAvailableModels[1].DisplayTitle == "Claude Opus 5.5" &&
                                     pCatalog.ModelsDrawerVisibility == Visibility.Visible &&
                                     pCatalog.IsModelsExpanded;

                // 悬浮窗 Antigravity 单端今日用量、速率与模型查询断言（隔离其他客户端记录）
                var wBefore = UsageStorage.GetAntigravityWidgetStats(DateTime.Now);
                var tsWidget = DateTime.Now.AddSeconds(2);
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-neon", 2400, 600, tsWidget,
                    cacheReadTokens: 1800, cacheWriteTokens: 0, durationMs: 6000, ttftMs: 950, sourceId: "selftest:ag:widget:1");
                UsageStorage.RecordUsage(UsageStorage.AgentCodex, "openai", "OpenAI", "gpt-5.4", 9000, 1000, tsWidget,
                    cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 5000, ttftMs: 400, sourceId: "selftest:codex:widget:1");
                UsageScanner.ScanAntigravityQuick();
                var wStats = UsageStorage.GetAntigravityWidgetStats(tsWidget);
                AppSettingsService.Current.FloatingWidgetAnchorX = 2544;
                AppSettingsService.Current.FloatingWidgetAnchorY = 1396;
                AppSettingsService.Current.FloatingWidgetAnchorRight = true;
                AppSettingsService.Current.FloatingWidgetAnchorBottom = true;
                AppSettingsService.Save();
                var reloadedSettings = AppSettingsService.Load();

                // 验证冷启动窄胶囊 -> 配额加载变宽 -> 展开详情 -> 收起胶囊 全程零漂移
                var waSim = new Rect(0, 0, 2560, 1400);
                var pNarrow = Dialogs.FloatingWidgetWindow.ComputeAnchoredPlacement(2544, 1396, true, true, 245, 58, waSim);
                var pWide = Dialogs.FloatingWidgetWindow.ComputeAnchoredPlacement(2544, 1396, true, true, 396, 58, waSim);
                var pExp = Dialogs.FloatingWidgetWindow.ComputeAnchoredPlacement(2544, 1396, true, true, 392, 420, waSim);
                var pCollapsed = Dialogs.FloatingWidgetWindow.ComputeAnchoredPlacement(2544, 1396, true, true, 396, 58, waSim);
                bool anchorStableOk = Math.Abs(pNarrow.Left - (2544 - 245)) < 0.01 &&
                                      Math.Abs(pWide.Left - 2148) < 0.01 &&
                                      Math.Abs(pWide.Top - 1338) < 0.01 &&
                                      Math.Abs(pExp.Left - (2544 - 392)) < 0.01 &&
                                      Math.Abs(pExp.Top - (1396 - 420)) < 0.01 &&
                                      Math.Abs(pCollapsed.Left - 2148) < 0.01 &&
                                      Math.Abs(pCollapsed.Top - 1338) < 0.01;

                // 验证打开「用量监控 · 反重力明细」+「反重力额度透视」及触发模态禁用广播时，桌面悬浮窗全程保持可点击（Win32 IsWindowEnabled == true）
                bool widgetClickableUnderDialogsOk = false;
                {
                    var fwProbe = new Dialogs.FloatingWidgetWindow(null!) { Opacity = 0, ShowActivated = false };
                    fwProbe.Show();
                    var fwHwnd = new System.Windows.Interop.WindowInteropHelper(fwProbe).Handle;
                    var uProbe = Dialogs.UsageMonitorWindow.ShowOrActivate(focusAntigravityTab: true);
                    var iProbe = Dialogs.AgQuotaInsightsDialog.ShowOrActivate();
                    bool enabledWithBothOpen = fwHwnd != IntPtr.Zero && Dialogs.FloatingWidgetWindow.IsWindowEnabled(fwHwnd);
                    Dialogs.FloatingWidgetWindow.SimulateModalDisableForTest(fwHwnd);
                    bool enabledAfterModalBroadcast = fwHwnd != IntPtr.Zero && Dialogs.FloatingWidgetWindow.IsWindowEnabled(fwHwnd);
                    bool agTabSelected = uProbe.TabAntigravityRadio.IsChecked == true;
                    iProbe.Close();
                    uProbe.Close();
                    fwProbe.ForceClose();
                    widgetClickableUnderDialogsOk = enabledWithBothOpen && enabledAfterModalBroadcast && agTabSelected;
                }

                bool widgetStatsOk = (wStats.TodayRequests - wBefore.TodayRequests) == 1 &&
                                     (wStats.TodayTotalTokens - wBefore.TodayTotalTokens) == 3000 &&
                                     Math.Abs(wStats.LastSpeedTokPerSec - 100.0) < 0.5 &&
                                     wStats.LastTtftMs == 950 &&
                                     wStats.LastModel == "gemini-4-neon" &&
                                     reloadedSettings.FloatingWidgetAnchorX == 2544 &&
                                     reloadedSettings.FloatingWidgetAnchorY == 1396 &&
                                      reloadedSettings.FloatingWidgetAnchorRight == true &&
                                     reloadedSettings.FloatingWidgetAnchorBottom == true &&
                                     anchorStableOk &&
                                     widgetClickableUnderDialogsOk;

                // Antigravity 2.x Hub 凭据结构往返与 app_storage.json 同步断言
                var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var syncTestProfile = new Models.Profile
                {
                    Email = "sync@example.com",
                    AccessToken = "ya29.test",
                    RefreshToken = "1//refresh",
                    ExpiryTimestamp = nowUnix + 3500
                };
                var credJson = Services.AgToolsService.BuildCredentialManagerJson(syncTestProfile, "custom_writer_123");
                var parsedCred = Services.AgToolsService.ParseCredentialManagerJson(credJson);
                var hubStoragePath = Services.AgPaths.HubAppStoragePath;
                Directory.CreateDirectory(Path.GetDirectoryName(hubStoragePath)!);
                File.WriteAllText(hubStoragePath, "{\"keepMe\":42}");
                Services.AgToolsService.WriteHubLastLoginEmail("sync@example.com");
                var hubStorageAfter = File.ReadAllText(hubStoragePath);
                bool agCredSyncOk = Services.AgAuthFlow.DefaultOAuthScopes.Contains("https://www.googleapis.com/auth/aicode", StringComparison.Ordinal) &&
                                    credJson.Contains("\"id_token_email\":\"sync@example.com\"", StringComparison.Ordinal) &&
                                    credJson.Contains("\"expires_in\":", StringComparison.Ordinal) &&
                                    parsedCred != null &&
                                    parsedCred.Email == "sync@example.com" &&
                                    parsedCred.AccessToken == "ya29.test" &&
                                    parsedCred.RefreshToken == "1//refresh" &&
                                    parsedCred.WriterId == "custom_writer_123" &&
                                    Services.AgToolsService.ReadHubLastLoginEmail() == "sync@example.com" &&
                                    hubStorageAfter.Contains("\"keepMe\"", StringComparison.Ordinal);

                // Antigravity 分池跳过已激活池与低功耗模型挑选断言
                var nowUtc = DateTime.UtcNow;
                var pPoolA = new Models.Profile
                {
                    Email = "poolA@example.com",
                    QuotaUpdatedAt = nowUtc,
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = nowUtc.AddHours(5).ToString("O"),
                    Quota3p5hFraction = 0.82,
                    Quota3p5hResetTime = nowUtc.AddHours(3).ToString("O"),
                    ModelQuotas = new List<Models.AgModelQuotaInfo>
                    {
                        new() { ModelId = "gemini-3.8-flash-high", IsPickerVisible = true },
                        new() { ModelId = "gemini-3.8-flash-low", IsPickerVisible = true },
                        new() { ModelId = "claude-sonnet-5-5-high", IsPickerVisible = true },
                        new() { ModelId = "claude-sonnet-5-5-low", IsPickerVisible = true },
                        new() { ModelId = "gemini-4-argon-low", IsPickerVisible = true }
                    }
                };
                var planA = pPoolA.EvaluatePoolActivationNeed(nowUtc);
                var pPoolB = new Models.Profile
                {
                    Email = "poolB@example.com",
                    QuotaUpdatedAt = nowUtc,
                    Quota5hFraction = 0.91,
                    Quota5hResetTime = nowUtc.AddHours(4).ToString("O"),
                    Quota3p5hFraction = 1.0,
                    Quota3p5hResetTime = nowUtc.AddHours(3).AddMinutes(10).ToString("O"),
                    ModelQuotas = pPoolA.ModelQuotas
                };
                var planB = pPoolB.EvaluatePoolActivationNeed(nowUtc);
                var gemPicked = Services.AgQuotaService.PickCliGeminiCandidates(pPoolA);
                var p3Picked = Services.AgQuotaService.PickCliThirdPartyCandidates(pPoolA);

                // Free (Starter) 账号：Gemini 无 5h、周桶余量仍为 1.0 但已进入倒计时；3P 虽带 3p-5h 待机但 3p-weekly 已激活 → 两池均须跳过
                var pFreeActive = new Models.Profile
                {
                    Email = "free@example.com",
                    SubscriptionTier = "Starter",
                    QuotaUpdatedAt = nowUtc,
                    Quota5hFraction = null,
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = nowUtc.AddDays(6).AddHours(23).AddMinutes(40).ToString("O"),
                    Quota3p5hFraction = 1.0,
                    Quota3p5hResetTime = nowUtc.AddHours(5).ToString("O"),
                    Quota3pWeeklyFraction = 0.9745,
                    Quota3pWeeklyResetTime = nowUtc.AddDays(6).AddHours(23).ToString("O"),
                    ModelQuotas = pPoolA.ModelQuotas
                };
                var planFree = pFreeActive.EvaluatePoolActivationNeed(nowUtc);

                // Free 账号刚激活完前 2 分钟：余量仍显示 1.0 且滑窗仍在 7 天附近，依靠 GeminiActivatedAt 仍判为已激活且 UI 徽章不为"未开始"
                var pFreeJustNow = new Models.Profile
                {
                    Email = "freejustnow@example.com",
                    SubscriptionTier = "Starter",
                    QuotaUpdatedAt = nowUtc,
                    QuotaWeeklyFraction = 1.0,
                    QuotaWeeklyResetTime = nowUtc.AddDays(7).ToString("O"),
                    GeminiActivatedAt = nowUtc.AddSeconds(-10)
                };
                bool freeJustNowOk = pFreeJustNow.EvaluatePoolActivationNeed(nowUtc).GeminiAlreadyActive &&
                                     pFreeJustNow.QuotaWeeklyCountdown != Services.I18nService.T("Ag.TimerNotStarted");

                var detectedIdeVer = Services.AgPaths.GetInstalledIdeVersion();
                bool agPoolSkipOk = planA.NeedGemini && !planA.NeedThirdParty && planA.ThirdPartyAlreadyActive && !planA.NeedArgon &&
                                    !planB.NeedsAnyCliCall && planB.AllSupportedAlreadyActive &&
                                    !planFree.NeedsAnyCliCall && planFree.GeminiAlreadyActive && planFree.ThirdPartyAlreadyActive &&
                                    freeJustNowOk &&
                                    !string.IsNullOrWhiteSpace(detectedIdeVer) &&
                                    detectedIdeVer != "2.23.1" &&
                                    gemPicked.FirstOrDefault() == "gemini-3.8-flash-low" &&
                                    p3Picked.FirstOrDefault() == "claude-sonnet-5-5-low";

                // Antigravity 离线多账号 Hook 子进程 + 历史配额快照分池回溯 + 子代理传播 + 未覆盖诚实留空断言
                Services.AgHookService.EnsureHookInstalled(true, Environment.ProcessPath);
                bool hookInstallOk = Services.AgHookService.IsHookInstalled() &&
                                     File.ReadAllText(Services.AgHookService.HooksConfigPath).Contains("--ag-hook", StringComparison.Ordinal);

                Services.AgToolsService.WriteHubLastLoginEmail("hookacct@example.com");
                string hookStdout = "";
                int hookExit = -1;
                var hookSw = System.Diagnostics.Stopwatch.StartNew();
                using (var hp = new System.Diagnostics.Process())
                {
                    hp.StartInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/d /s /c \"\"{Environment.ProcessPath}\" --ag-hook\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        StandardOutputEncoding = Encoding.UTF8,
                    };
                    hp.StartInfo.Environment["APISWITCH_APPDATA"] = Environment.GetEnvironmentVariable("APISWITCH_APPDATA") ?? "";
                    hp.StartInfo.Environment["APISWITCH_HOME"] = Environment.GetEnvironmentVariable("APISWITCH_HOME") ?? "";
                    hp.Start();
                    await hp.StandardInput.WriteAsync("{\"conversationId\":\"conv-offline-1\",\"hookEventName\":\"Stop\",\"terminationReason\":\"NO_TOOL_CALL\"}");
                    hp.StandardInput.Close();
                    hookStdout = await hp.StandardOutput.ReadToEndAsync();
                    hp.WaitForExit(5000);
                    hookExit = hp.ExitCode;
                }
                hookSw.Stop();

                var loadedHookTurns = Services.AgHookService.LoadTurnEntries().Entries;
                bool hookExecOk = hookExit == 0 &&
                                  hookStdout.Trim() == "{\"decision\":\"stop\"}" &&
                                  loadedHookTurns.Any(x => x.ConversationId == "conv-offline-1" && x.Email == "hookacct@example.com");

                Services.AgHookService.EnsureHookInstalled(false);
                bool hookUninstallOk = !Services.AgHookService.IsHookInstalled();

                // 模拟历史配额快照：同时间段 alpha 扣减 gemini-5h，beta 扣减 3p-5h
                var histT0 = new DateTime(2026, 10, 15, 10, 0, 0, DateTimeKind.Utc);
                var histReset = histT0.AddHours(4);
                UsageStorage.RecordQuotaSnapshot("alpha@example.com", "gemini-5h", 1.0, histReset, histT0);
                UsageStorage.RecordQuotaSnapshot("alpha@example.com", "gemini-5h", 0.92, histReset, histT0.AddSeconds(120));
                UsageStorage.RecordQuotaSnapshot("beta@example.com", "3p-5h", 0.85, histReset, histT0);
                UsageStorage.RecordQuotaSnapshot("beta@example.com", "3p-5h", 0.74, histReset, histT0.AddSeconds(120));

                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-neon",
                    1000, 200, histT0.AddSeconds(60).ToLocalTime(), 0, 0, 1500, 300, "ag:conv-gem-hist:1");
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "claude-opus-5-5",
                    2000, 400, histT0.AddSeconds(60).ToLocalTime(), 0, 0, 2500, 400, "ag:conv-3p-hist:1");
                // 同对话后续步骤（超出 120s 快照窗口）与子代理步骤应自动继承 alpha@example.com
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-neon",
                    500, 100, histT0.AddSeconds(360).ToLocalTime(), 0, 0, 1000, 200, "ag:conv-gem-hist:2");
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-3.8-flash",
                    300, 50, histT0.AddSeconds(370).ToLocalTime(), 0, 0, 800, 150, "ag:sub-gem-hist:1");
                // 离线 Hook 捕获的步骤应精确归属给 hookacct@example.com
                var hookStepTs = DateTime.UtcNow.AddSeconds(-3);
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-carbon",
                    800, 150, hookStepTs.ToLocalTime(), 0, 0, 1200, 250, "ag:conv-offline-1:1");
                // 远古无快照无 Hook 的孤立事件应诚实保留未区分
                var ancientTs = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-neon",
                    400, 80, ancientTs.ToLocalTime(), 0, 0, 900, 200, "ag:conv-ancient-0:1");

                var testParentMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["sub-gem-hist"] = "conv-gem-hist"
                };

                // 模拟同一长对话中途切号：old@example.com 在 T0 结束上一回合 (Stop Hook)，
                // 用户在 T0+20s 切换到 new@example.com 并启动新长回合（新回合 Stop 尚未触发），
                // 新产生的步骤绝不能向过去倒推归给 old@example.com，而应立即归入当前活跃会话 new@example.com！
                var swBaseUtc = new DateTime(2026, 10, 20, 10, 0, 0, DateTimeKind.Utc);
                var swHooks = new List<Services.AgHookService.HookTurnEntry>(loadedHookTurns)
                {
                    new(new DateTimeOffset(swBaseUtc).ToUnixTimeSeconds(), "conv-mid-switch", "old@example.com")
                };
                UsageStorage.RecordAccountSession("old@example.com", swBaseUtc.AddMinutes(-5));
                UsageStorage.RecordAccountSession("old@example.com", swBaseUtc.AddSeconds(2));
                UsageStorage.RecordAccountSession("new@example.com", swBaseUtc.AddSeconds(20));
                UsageStorage.RecordAccountSession("new@example.com", swBaseUtc.AddSeconds(300));
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "", "Antigravity", "gemini-4-carbon",
                    1500, 300, swBaseUtc.AddSeconds(180).ToLocalTime(), 0, 0, 1200, 200, "ag:conv-mid-switch:2");

                int acctEnriched = UsageStorage.EnrichAntigravityAccounts(testParentMap, swHooks);

                long qFrom = new DateTimeOffset(ancientTs.AddHours(-1)).ToUnixTimeSeconds();
                long qTo = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
                // 1) 通用供应商明细表必须将 Antigravity 合并为单一 "Antigravity"
                var mergedPm = UsageStorage.GetProviderModelTotals(qFrom, qTo, 100, UsageStorage.AgentAntigravity);
                bool mergedProviderOk = mergedPm.Count > 0 && mergedPm.All(x => x.Provider == "Antigravity");

                // 2) 反重力专属明细查询必须按 Google 邮箱独立拆分
                var agAcctPm = UsageStorage.GetAntigravityAccountModelTotals(qFrom, qTo, 100);
                long alphaTokens = agAcctPm.Where(x => x.AccountEmail == "alpha@example.com").Sum(x => x.InTokens + x.OutTokens);
                long betaTokens = agAcctPm.Where(x => x.AccountEmail == "beta@example.com").Sum(x => x.InTokens + x.OutTokens);
                long hookTokens = agAcctPm.Where(x => x.AccountEmail == "hookacct@example.com").Sum(x => x.InTokens + x.OutTokens);
                long midSwitchNewTokens = agAcctPm.Where(x => x.AccountEmail == "new@example.com").Sum(x => x.InTokens + x.OutTokens);
                long midSwitchOldTokens = agAcctPm.Where(x => x.AccountEmail == "old@example.com").Sum(x => x.InTokens + x.OutTokens);
                bool ancientUnattributed = agAcctPm.Any(x => x.AccountEmail == "" && (x.InTokens + x.OutTokens) >= 480) &&
                                           midSwitchNewTokens == 1800 && midSwitchOldTokens == 0;

                // 3) 官方等比 API 计费断言（核对 pricing_ledger_v1.json 实测样本：2577 新增输入 + 12468 缓存读取 + 337 输出 = $0.004132）
                double sampleFlashCost = Services.UsagePricingService.EstimateCostUsd(
                    "gemini-3.8-flash-medium", UsageStorage.AgentAntigravity,
                    inTokens: 2577 + 12468, outTokens: 337, cacheReadTokens: 12468, cacheWriteTokens: 0);
                double sampleClaudeCost = Services.UsagePricingService.EstimateCostUsd(
                    "claude-opus-5-5", UsageStorage.AgentAntigravity,
                    inTokens: 1_000_000, outTokens: 100_000, cacheReadTokens: 900_000, cacheWriteTokens: 0);
                // Claude Opus 5.5: 100k fresh * $5/M ($0.50) + 900k cache * $0.50/M ($0.45) + 100k out * $25/M ($2.50) = $3.45
                // 4) 四层动态价格解析 + 多供应商同模型差异化定价断言
                var stagedDyn = new Dictionary<string, Services.CachedModelRateDto>(StringComparer.OrdinalIgnoreCase);
                int mdParsed = Services.UsagePricingService.ParseModelsDevJson(
                    "{\"future-lab\":{\"models\":{\"super-llm-9\":{\"cost\":{\"input\":4.0,\"output\":20.0,\"cache_read\":0.4,\"cache_write\":5.0}}}}}",
                    stagedDyn);
                int orParsed = Services.UsagePricingService.ParseOpenRouterJson(
                    "{\"data\":[{\"id\":\"open-org/nova-x1\",\"pricing\":{\"prompt\":\"0.0000015\",\"completion\":\"0.000006\",\"input_cache_read\":\"0.00000015\"}}]}",
                    stagedDyn);
                var learnedAg = Services.UsagePricingService.LearnRatesFromAntigravityLedgerJson(
                    "{\"calls\":{\"c1\":{\"isPriced\":true,\"modelKey\":\"gemini-9-ultra\",\"inputTokens\":10000,\"cacheReadTokens\":0,\"outputTokens\":1000,\"costUSD\":0.045},\"c2\":{\"isPriced\":true,\"modelKey\":\"gemini-9-ultra\",\"inputTokens\":20000,\"cacheReadTokens\":10000,\"outputTokens\":500,\"costUSD\":0.0705},\"c3\":{\"isPriced\":true,\"modelKey\":\"gemini-9-ultra\",\"inputTokens\":5000,\"cacheReadTokens\":20000,\"outputTokens\":2000,\"costUSD\":0.051}}}");
                // gemini-9-ultra: P_in=$3.0/M, P_cr=$0.3/M, P_out=$15.0/M
                // c1: 0.01*3 + 0 + 0.001*15 = 0.045; c2: 0.02*3 + 0.01*0.3 + 0.0005*15 = 0.06+0.003+0.0075=0.0705; c3: 0.005*3 + 0.02*0.3 + 0.002*15 = 0.015+0.006+0.03=0.051
                bool dynParseOk = mdParsed == 1 &&
                                  orParsed == 1 &&
                                  stagedDyn.TryGetValue("super-llm-9", out var slRate) &&
                                  Math.Abs(slRate.Input - 4.0) < 0.001 &&
                                  stagedDyn.TryGetValue("nova-x1", out var nvRate) &&
                                  Math.Abs(nvRate.Input - 1.5) < 0.001 &&
                                  Math.Abs(nvRate.Output - 6.0) < 0.001 &&
                                  learnedAg.TryGetValue("gemini-9-ultra", out var g9Rate) &&
                                  Math.Abs(g9Rate.InputPerMillion - 3.0) < 0.01 &&
                                  Math.Abs(g9Rate.CacheReadPerMillion - 0.3) < 0.01 &&
                                  Math.Abs(g9Rate.OutputPerMillion - 15.0) < 0.01;

                // 同款模型 gpt-5.4 在不同供应商下：默认原价($2.5/$15) vs relay-20pct(0.2x -> $0.5/$3) vs relay-exact(精确覆盖 $1.0/$4，且不与同站倍率叠乘) vs relay-free(0x -> $0)
                Services.UsagePricingService.SaveOverrides(new Services.PricingOverridesConfig
                {
                    AutoSyncCloudPrices = false,
                    ProviderMultipliers = new List<Services.ProviderMultiplierRule>
                    {
                        new() { Provider = "relay-20pct", Multiplier = 0.2, Enabled = true },
                        new() { Provider = "relay-exact", Multiplier = 0.5, Enabled = true },
                        new() { Provider = "relay-free", Multiplier = 0.0, Enabled = true }
                    },
                    ModelOverrides = new List<Services.ModelPriceOverrideRule>
                    {
                        new() { Provider = "relay-exact", Model = "gpt-5.4", InputPerMillion = 1.0, OutputPerMillion = 4.0, CacheReadPerMillion = 0.1, Enabled = true }
                    }
                });

                double costOfficial = Services.UsagePricingService.EstimateCostUsd("gpt-5.4", "openai", UsageStorage.AgentCodex, 1_000_000, 100_000, 0, 0);   // 2.5 + 1.5 = 4.0
                double cost20Pct = Services.UsagePricingService.EstimateCostUsd("gpt-5.4", "relay-20pct", UsageStorage.AgentCodex, 1_000_000, 100_000, 0, 0); // 4.0 * 0.2 = 0.8
                double costExact = Services.UsagePricingService.EstimateCostUsd("gpt-5.4", "relay-exact", UsageStorage.AgentCodex, 1_000_000, 100_000, 0, 0); // 1.0 + 0.4 = 1.4 (not * 0.5!)
                double costExactOtherModel = Services.UsagePricingService.EstimateCostUsd("claude-sonnet-4-6", "relay-exact", UsageStorage.AgentClaudeCli, 1_000_000, 100_000, 0, 0); // (3.0 + 1.5) * 0.5 = 2.25
                double costFree = Services.UsagePricingService.EstimateCostUsd("gpt-5.4", "relay-free", UsageStorage.AgentCodex, 1_000_000, 100_000, 0, 0);   // 0.0

                var testHoverRow = new Dialogs.UsageMonitorWindow.ModelRowVM
                {
                    Name = "gpt-5.4",
                    RawModel = "gpt-5.4",
                    ProviderKey = "relay-20pct",
                    ProviderLabel = "relay-20pct",
                    AgentKey = UsageStorage.AgentCodex,
                    InTokens = 1_000_000,
                    OutTokens = 100_000,
                    CostUsd = cost20Pct
                };
                var testHoverCard = testHoverRow.HoverCard;
                bool hoverCardOk = testHoverCard.ModelTitle == "gpt-5.4" &&
                                   testHoverCard.ProviderDisplay.Contains("relay-20pct", StringComparison.Ordinal) &&
                                   testHoverCard.InputRateText == "$0.50" &&
                                   testHoverCard.OutputRateText == "$3.00" &&
                                   testHoverCard.SourceBadgeText.Contains("0.2x", StringComparison.Ordinal);

                bool multiProvPricingOk = dynParseOk &&
                                          hoverCardOk &&
                                          Math.Abs(costOfficial - 4.0) < 0.001 &&
                                          Math.Abs(cost20Pct - 0.8) < 0.001 &&
                                          Math.Abs(costExact - 1.4) < 0.001 &&
                                          Math.Abs(costExactOtherModel - 2.25) < 0.001 &&
                                          Math.Abs(costFree) < 0.00001;

                bool pricingOk = Math.Abs(sampleFlashCost - 0.00413185) < 0.00001 &&
                                 Math.Abs(sampleClaudeCost - 3.45) < 0.001 &&
                                 Services.UsagePricingService.FormatUsd(sampleClaudeCost) == "$3.45" &&
                                 multiProvPricingOk;

                // 5) 反重力账号额度与损耗透视引擎断言：100% 池上限反推 + 月账单周期 + 到期作废浪费 + 滚动发版去抖 + 多账号官方集体重置红利
                Services.UsagePricingService.SaveOverrides(new Services.PricingOverridesConfig { AutoSyncCloudPrices = false });
                var refLocal = new DateTime(2026, 11, 25, 18, 0, 0, DateTimeKind.Local);
                long ToEpoch(DateTime localDt) => new DateTimeOffset(localDt.ToUniversalTime()).ToUnixTimeSeconds();

                var profIns1 = new Models.Profile
                {
                    Name = "ins1",
                    Email = "ins1@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    BillingCycleDay = 10,
                    Quota3pWeeklyFraction = 1.0,
                    Quota3pWeeklyResetTime = new DateTime(2026, 11, 28, 15, 2, 0, DateTimeKind.Local).ToUniversalTime().ToString("O"),
                    QuotaWeeklyFraction = 0.85,
                    QuotaWeeklyResetTime = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Local).ToUniversalTime().ToString("O"),
                    QuotaUpdatedAt = refLocal.ToUniversalTime()
                };
                var profIns2 = new Models.Profile
                {
                    Name = "ins2",
                    Email = "ins2@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    BillingCycleDay = 10,
                    Quota3pWeeklyFraction = 1.0,
                    Quota3pWeeklyResetTime = new DateTime(2026, 11, 28, 15, 3, 0, DateTimeKind.Local).ToUniversalTime().ToString("O"),
                    QuotaUpdatedAt = refLocal.ToUniversalTime()
                };

                // 周期 A：11-12 至 11-18 正常到期重置（消耗 $10 掉电 50% -> 反推 100% 上限 = $20；到期剩余 50% -> 作废浪费 $10）
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "ag:ins1@example.com", "ins1@example.com",
                    "claude-opus-5-5", 2_000_000, 0, new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Local),
                    cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 0, ttftMs: 0, sourceId: "ag:ins1:c1");
                // 周期 B：11-18 至 11-21 消耗 $8（掉电 40% 至 60%），原定 11-25 重置，但 11-21 15:02 与 ins2 一起发生官方集体重置（含 5 分钟发版节点回跳抖动）
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "ag:ins1@example.com", "ins1@example.com",
                    "claude-opus-5-5", 1_600_000, 0, new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Local),
                    cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 0, ttftMs: 0, sourceId: "ag:ins1:c2");

                using (var qConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={UsageStorage.DbPath}"))
                {
                    qConn.Open();
                    void InsSnap(string em, string bkt, DateTime tLocal, double rem, DateTime rstLocal)
                    {
                        using var qc = qConn.CreateCommand();
                        qc.CommandText = "INSERT INTO quota_snapshots(ts, account_email, bucket, remaining_fraction, reset_time) VALUES ($t, $e, $b, $r, $rt);";
                        qc.Parameters.AddWithValue("$t", ToEpoch(tLocal));
                        qc.Parameters.AddWithValue("$e", em);
                        qc.Parameters.AddWithValue("$b", bkt);
                        qc.Parameters.AddWithValue("$r", rem);
                        qc.Parameters.AddWithValue("$rt", ToEpoch(rstLocal));
                        qc.ExecuteNonQuery();
                    }

                    var sched1 = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Local);
                    var sched2 = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Local);
                    var sched3 = new DateTime(2026, 11, 28, 15, 2, 0, DateTimeKind.Local);

                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 12, 12, 0, 0, DateTimeKind.Local), 1.00, sched1);
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 18, 11, 50, 0, DateTimeKind.Local), 0.50, sched1);
                    // 11-18 12:05 正常到期回满
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 18, 12, 5, 0, DateTimeKind.Local), 1.00, sched2);
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 21, 14, 50, 0, DateTimeKind.Local), 0.60, sched2);
                    // 11-21 15:02 官方提前集体重置 + 15:07 短暂节点脏读回跳 0.60 + 15:12 恢复 1.00
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 21, 15, 2, 0, DateTimeKind.Local), 1.00, sched3);
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 21, 15, 7, 0, DateTimeKind.Local), 0.60, sched2);
                    InsSnap("ins1@example.com", "3p-weekly", new DateTime(2026, 11, 21, 15, 12, 0, DateTimeKind.Local), 1.00, sched3);

                    // 账号 2 在同一 45 分钟窗口内从 55% 提前回满 -> 触发多账号集体重置聚类
                    var ins2Sched = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Local);
                    InsSnap("ins2@example.com", "3p-weekly", new DateTime(2026, 11, 19, 10, 0, 0, DateTimeKind.Local), 1.00, ins2Sched);
                    InsSnap("ins2@example.com", "3p-weekly", new DateTime(2026, 11, 21, 14, 55, 0, DateTimeKind.Local), 0.55, ins2Sched);
                    InsSnap("ins2@example.com", "3p-weekly", new DateTime(2026, 11, 21, 15, 5, 0, DateTimeKind.Local), 1.00, sched3);
                }

                var insReport = Services.AgQuotaAnalyticsService.AnalyzeAccount(
                    profIns1, new[] { profIns1, profIns2 }, monthOffset: 0, nowLocalOverride: refLocal);
                var p3Pool = insReport.Pools.FirstOrDefault(x => x.BucketId == Services.AgQuotaAnalyticsService.Bucket3pWeekly);

                // 5.1 纯单号实测反推 + 零虚拟先验 + 异地空跌过滤断言：
                // ins1 具备真实消耗（$18 / 90% = $20.00）；同为 Pro 的 ins2 虽掉电 45% 但本地 $0 日志（异地空跌），绝不借用 ins1 的 $20 也绝不伪造虚拟值；Starter 免费号同样不显示虚拟猜测值
                var profStarter = new Models.Profile
                {
                    Name = "free1",
                    Email = "free1@example.com",
                    SubscriptionTier = "Starter",
                    Quota3pWeeklyFraction = 1.0,
                    QuotaUpdatedAt = refLocal.ToUniversalTime()
                };
                var insReport2 = Services.AgQuotaAnalyticsService.AnalyzeAccount(
                    profIns2, new[] { profIns1, profIns2, profStarter }, monthOffset: 0, nowLocalOverride: refLocal);
                var insReportFree = Services.AgQuotaAnalyticsService.AnalyzeAccount(
                    profStarter, new[] { profIns1, profIns2, profStarter }, monthOffset: 0, nowLocalOverride: refLocal);
                var p3Pool2 = insReport2.Pools.FirstOrDefault(x => x.BucketId == Services.AgQuotaAnalyticsService.Bucket3pWeekly);
                var p3PoolFree = insReportFree.Pools.FirstOrDefault(x => x.BucketId == Services.AgQuotaAnalyticsService.Bucket3pWeekly);
                bool noCrossAcctCapBleedOk = p3Pool != null && p3Pool2 != null && p3PoolFree != null &&
                                             p3Pool.IsMeasuredFromHistory && Math.Abs(p3Pool.EstimatedCapUsd - 20.0) < 0.01 &&
                                             !p3Pool2.IsMeasuredFromHistory && Math.Abs(p3Pool2.EstimatedCapUsd) < 0.001 &&
                                             !p3PoolFree.IsMeasuredFromHistory && Math.Abs(p3PoolFree.EstimatedCapUsd) < 0.001;

                // 5.1b 周限耗尽硬封顶 5H 断言：账号前期有真实 Gemini 消费（$3.00 掉电 20% -> 实测满额 $15.00），随后周限耗尽为 0% 且到期 5H 被接口返回为 100%，界面与透视引擎均锁定 5H 为 0% / $0.00 / 周限已尽，且不产生假 5H 回满事件
                var profWkZero = new Models.Profile
                {
                    Name = "wkzero",
                    Email = "wkzero@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    Quota5hFraction = 1.0,
                    Quota5hResetTime = refLocal.AddHours(5).ToUniversalTime().ToString("O"),
                    QuotaWeeklyFraction = 0.0,
                    QuotaWeeklyResetTime = refLocal.AddDays(3).ToUniversalTime().ToString("O"),
                    QuotaUpdatedAt = refLocal.ToUniversalTime()
                };
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "ag:wkzero@example.com", "wkzero@example.com",
                    "gemini-4-neon", 1_500_000, 0, refLocal.AddHours(-2),
                    cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 0, ttftMs: 0, sourceId: "ag:wkzero:g1");
                using (var wzConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={UsageStorage.DbPath}"))
                {
                    wzConn.Open();
                    void InsWzSnap(string bkt, DateTime tLoc, double rem, DateTime rstLoc)
                    {
                        using var wc = wzConn.CreateCommand();
                        wc.CommandText = "INSERT INTO quota_snapshots(ts, account_email, bucket, remaining_fraction, reset_time) VALUES ($t, 'wkzero@example.com', $b, $r, $rt);";
                        wc.Parameters.AddWithValue("$t", ToEpoch(tLoc));
                        wc.Parameters.AddWithValue("$b", bkt);
                        wc.Parameters.AddWithValue("$r", rem);
                        wc.Parameters.AddWithValue("$rt", ToEpoch(rstLoc));
                        wc.ExecuteNonQuery();
                    }
                    InsWzSnap("gemini-weekly", refLocal.AddHours(-3), 0.05, refLocal.AddDays(3));
                    InsWzSnap("gemini-weekly", refLocal.AddMinutes(-10), 0.0, refLocal.AddDays(3));
                    InsWzSnap("gemini-weekly", refLocal.AddMinutes(-2), 0.0, refLocal.AddDays(3));
                    InsWzSnap("gemini-5h", refLocal.AddHours(-3), 0.40, refLocal.AddMinutes(-3));
                    InsWzSnap("gemini-5h", refLocal.AddMinutes(-10), 0.20, refLocal.AddMinutes(-3));
                    InsWzSnap("gemini-5h", refLocal.AddMinutes(-2), 1.00, refLocal.AddHours(5));
                }
                Services.AgQuotaAnalyticsService.WarmAccountCapCache(new[] { profIns1, profIns2, profStarter, profWkZero });
                var wkZeroReport = Services.AgQuotaAnalyticsService.AnalyzeAccount(
                    profWkZero, new[] { profIns1, profIns2, profStarter, profWkZero }, monthOffset: 0, nowLocalOverride: refLocal);
                var wkZeroGem5h = wkZeroReport.Pools.First(x => x.BucketId == Services.AgQuotaAnalyticsService.BucketGemini5h);
                bool weeklyBlocks5hOk =
                    string.IsNullOrEmpty(profIns2.Quota3pWeeklyUsdText) &&
                    string.IsNullOrEmpty(profStarter.Quota3pWeeklyUsdText) &&
                    profWkZero.EffectiveQuota5hFraction == 0.0 &&
                    Math.Abs(profWkZero.Quota5hPercentValue) < 0.001 &&
                    profWkZero.Quota5hPercentText == "0%" &&
                    profWkZero.Quota5hCountdown == I18nService.T("Ag.BlockedByWeekly") &&
                    profWkZero.Quota5hUsdText == "≈ $0.00 / $15.00" &&
                    !wkZeroGem5h.IsStandby &&
                    Math.Abs(wkZeroGem5h.RemainingFraction) < 0.001 &&
                    Math.Abs(wkZeroGem5h.EstimatedRemainingUsd) < 0.001 &&
                    Math.Abs(wkZeroGem5h.EstimatedCapUsd - 15.0) < 0.05 &&
                    wkZeroReport.AccountResetHistory.Count(r => r.BucketId == Services.AgQuotaAnalyticsService.BucketGemini5h) == 0;

                // 5.2 快照锚点后未轮询增量扣减断言：在 QuotaUpdatedAt 之后 60s 新增 $2.00 (claude 400k in) 消耗，池上限不虚涨且剩余估值平滑扣减
                var gemBefore = insReport.Pools.First(x => x.BucketId == Services.AgQuotaAnalyticsService.Bucket3pWeekly);
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "ag:ins1@example.com", "ins1@example.com",
                    "claude-opus-5-5", 400_000, 0, refLocal.AddSeconds(60),
                    cacheReadTokens: 0, cacheWriteTokens: 0, durationMs: 0, ttftMs: 0, sourceId: "ag:ins1:pending-after-snap");
                var insReportAfterPending = Services.AgQuotaAnalyticsService.AnalyzeAccount(
                    profIns1, new[] { profIns1, profIns2 }, monthOffset: 0, nowLocalOverride: refLocal.AddMinutes(2));
                var p3AfterPending = insReportAfterPending.Pools.First(x => x.BucketId == Services.AgQuotaAnalyticsService.Bucket3pWeekly);
                bool pendingDeductOk = Math.Abs(p3AfterPending.EstimatedCapUsd - gemBefore.EstimatedCapUsd) < 0.05 &&
                                       Math.Abs((gemBefore.EstimatedRemainingUsd - p3AfterPending.EstimatedRemainingUsd) - 2.0) < 0.05;

                // 5.3 CLI 换绑保护锁 + 桌面悬浮窗按当前账号过滤 + 配额零变/唯一扣减矛盾纠偏断言
                Services.AgHookService.BeginCliCredentialSwap("real-ide@example.com", "cli-temp@example.com", ttlSeconds: 60);
                bool cliSwapGuardOk = Services.AgHookService.ReadCurrentAntigravityEmailFast() == "real-ide@example.com";
                Services.AgHookService.EndCliCredentialSwap();
                cliSwapGuardOk = cliSwapGuardOk && !Services.AgHookService.TryGetActiveCliSwapGuard(out _, out _);

                var wStatsIns1 = UsageStorage.GetAntigravityWidgetStats("ins1@example.com", new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Local));
                var wStatsIns2 = UsageStorage.GetAntigravityWidgetStats("ins2@example.com", new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Local));
                bool widgetPerAcctOk = wStatsIns1.TodayTotalTokens == 1_600_000 && wStatsIns2.TodayTotalTokens == 0;

                var contraTime = new DateTime(2026, 11, 24, 10, 15, 0, DateTimeKind.Local);
                var contraSched = new DateTime(2026, 11, 24, 15, 0, 0, DateTimeKind.Local);
                UsageStorage.RecordUsage(UsageStorage.AgentAntigravity, "ag:staleb@example.com", "Antigravity · staleb@example.com",
                    "gemini-4-carbon", 3500, 500, contraTime, 0, 0, 800, 150, "ag:conv-contradict:1");
                using (var cConn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={UsageStorage.DbPath}"))
                {
                    cConn.Open();
                    void InsContraSnap(string em, DateTime tLoc, double rem)
                    {
                        using var cc = cConn.CreateCommand();
                        cc.CommandText = "INSERT INTO quota_snapshots(ts, account_email, bucket, remaining_fraction, reset_time) VALUES ($t, $e, 'gemini-5h', $r, $rt);";
                        cc.Parameters.AddWithValue("$t", ToEpoch(tLoc));
                        cc.Parameters.AddWithValue("$e", em);
                        cc.Parameters.AddWithValue("$r", rem);
                        cc.Parameters.AddWithValue("$rt", ToEpoch(contraSched));
                        cc.ExecuteNonQuery();
                    }
                    InsContraSnap("staleb@example.com", contraTime.AddMinutes(-10), 1.00);
                    InsContraSnap("staleb@example.com", contraTime.AddMinutes(10), 1.00);
                    InsContraSnap("reala@example.com", contraTime.AddMinutes(-10), 0.90);
                    InsContraSnap("reala@example.com", contraTime.AddMinutes(10), 0.80);
                }
                int contraHealed = UsageStorage.EnrichAntigravityAccounts(
                    reconcileFromTs: ToEpoch(contraTime.AddHours(-1)));
                var agAcctAfterContra = UsageStorage.GetAntigravityAccountModelTotals(qFrom, qTo, 100);
                long realaTok = agAcctAfterContra.Where(x => x.AccountEmail == "reala@example.com").Sum(x => x.InTokens + x.OutTokens);
                long stalebTok = agAcctAfterContra.Where(x => x.AccountEmail == "staleb@example.com").Sum(x => x.InTokens + x.OutTokens);
                bool contradictionHealOk = contraHealed >= 1 && realaTok == 4000 && stalebTok == 0;

                // 5.4 跨设备通用 JSON 账号导出与多格式兼容导入往返断言（兼容 APISwitch 无损还原 + Tools 精简格式导入）
                var expSrc = new Models.Profile
                {
                    Name = "ExportPro",
                    Email = "export-pro@example.com",
                    SubscriptionTier = "Google AI Pro",
                    IsPaidSubscription = true,
                    BillingCycleDay = 18,
                    AccessToken = "ya29.test-at",
                    RefreshToken = "1//test-rt-export",
                    IdToken = "eyJ.test",
                    ExpiryTimestamp = ToEpoch(refLocal.AddHours(1)),
                    Quota5hFraction = 0.72,
                    QuotaWeeklyFraction = 0.64,
                    DeviceProfile = new Models.DeviceProfile { MachineId = "mach-123", DevDeviceId = "dev-456" }
                };
                string exportedBundleJson = Services.AgToolsService.ExportAccountsToJsonString(new[] { expSrc });
                var reimportedA = Services.AgToolsService.ImportAccountsFromJsonText(exportedBundleJson);
                var reimportedB = Services.AgToolsService.ImportAccountsFromJsonText("[{\"email\":\"tools-min@example.com\",\"refresh_token\":\"1//rt-min-only\"}]");
                var storedPro = Services.ProfileStore.Load().FirstOrDefault(x => x.Email == "export-pro@example.com");
                var storedMin = Services.ProfileStore.Load().FirstOrDefault(x => x.Email == "tools-min@example.com");
                bool agExportImportOk =
                    exportedBundleJson.Contains("\"refresh_token\": \"1//test-rt-export\"", StringComparison.Ordinal) &&
                    reimportedA.Count == 1 && reimportedB.Count == 1 &&
                    storedPro != null &&
                    storedPro.RefreshToken == "1//test-rt-export" &&
                    storedPro.IsPaidSubscription == true &&
                    storedPro.BillingCycleDay == 18 &&
                    Math.Abs((storedPro.QuotaWeeklyFraction ?? 0) - 0.64) < 0.001 &&
                    storedPro.DeviceProfile?.MachineId == "mach-123" &&
                    storedPro.Values.Count > 0 &&
                    storedMin != null &&
                    storedMin.RefreshToken == "1//rt-min-only";

                // 5.5 桌面悬浮窗状态记忆持久化断言：确保托盘收起、应用退出与窗口销毁均绝不误覆写上次开启状态，且显式开关精确落盘
                Services.AppSettingsService.Current.FloatingWidgetEnabled = true;
                Services.AppSettingsService.Save();
                Services.AppSettingsService.Reload();
                bool widgetRememberOn = Services.AppSettingsService.Current.FloatingWidgetEnabled;
                var testMwForWidget = new MainWindow();
                var testFw = new Dialogs.FloatingWidgetWindow(testMwForWidget);
                testFw.UpdateProfiles(new[] { expSrc });
                testMwForWidget.MarkExitingForTest();
                testFw.Close();
                testMwForWidget.Close();
                Services.AppSettingsService.Reload();
                bool widgetSurvivesWindowClose = Services.AppSettingsService.Current.FloatingWidgetEnabled;
                Services.AppSettingsService.Current.FloatingWidgetEnabled = false;
                Services.AppSettingsService.Save();
                Services.AppSettingsService.Reload();
                bool widgetRememberOff = !Services.AppSettingsService.Current.FloatingWidgetEnabled;
                Services.AppSettingsService.Current.FloatingWidgetEnabled = true;
                Services.AppSettingsService.Save();

                // 5.6 桌面悬浮窗防消失自愈断言：模拟 Win+D 剥夺 WS_EX_TOPMOST、Win32 强行 SW_HIDE 隐藏及坐标越界 (-50000)，验证 EnsureAliveAndTopmost 无焦点恢复可见、置顶与屏幕内位置，且显式隐藏后绝不误弹回
                bool widgetSelfHealOk = false;
                var healMw = new MainWindow();
                var healFw = new Dialogs.FloatingWidgetWindow(healMw);
                try
                {
                    healFw.UpdateProfiles(new[] { expSrc });
                    healFw.Show();
                    healFw.RestoreAfterShow();
                    var fwHwnd = new System.Windows.Interop.WindowInteropHelper(healFw).Handle;
                    // 模拟外部剥夺置顶 + 强行隐藏 + 坐标飞出屏幕外
                    Dialogs.FloatingWidgetWindow.SetWindowPos(
                        fwHwnd, Dialogs.FloatingWidgetWindow.HWND_NOTOPMOST, 0, 0, 0, 0,
                        Dialogs.FloatingWidgetWindow.SWP_NOMOVE | Dialogs.FloatingWidgetWindow.SWP_NOSIZE | Dialogs.FloatingWidgetWindow.SWP_NOACTIVATE);
                    Dialogs.FloatingWidgetWindow.ShowWindow(fwHwnd, Dialogs.FloatingWidgetWindow.SW_HIDE);
                    healFw.Left = -50000;
                    healFw.Top = -50000;
                    bool strippedTopmost = !Dialogs.FloatingWidgetWindow.HasTopmostExStyle(fwHwnd);

                    healFw.EnsureAliveAndTopmost();
                    bool healedVisible = Dialogs.FloatingWidgetWindow.IsWindowVisible(fwHwnd);
                    bool healedTopmost = Dialogs.FloatingWidgetWindow.HasTopmostExStyle(fwHwnd);
                    bool healedBounds = healFw.Left > -10000 && healFw.Top > -10000 && healFw.WindowState == WindowState.Normal;

                    // 显式隐藏后调用 EnsureAliveAndTopmost 绝不能误弹回
                    healFw.PrepareForHide();
                    healFw.Hide();
                    healFw.EnsureAliveAndTopmost();
                    bool explicitHideRespected = !Dialogs.FloatingWidgetWindow.IsWindowVisible(fwHwnd);

                    widgetSelfHealOk = strippedTopmost && healedVisible && healedTopmost && healedBounds && explicitHideRespected;
                }
                finally
                {
                    healMw.MarkExitingForTest();
                    healFw.ForceClose();
                    healMw.Close();
                }

                bool widgetPersistOk = widgetRememberOn && widgetSurvivesWindowClose && widgetRememberOff && widgetSelfHealOk;

                bool agQuotaInsightOk =
                    insReport.PeriodStartLocal.Date == new DateTime(2026, 11, 10) &&
                    insReport.PeriodEndLocal.Date == new DateTime(2026, 12, 10) &&
                    Math.Abs(insReport.ActualConsumedUsd - 18.0) < 0.01 &&
                    p3Pool != null && p3Pool.IsMeasuredFromHistory && Math.Abs(p3Pool.EstimatedCapUsd - 20.0) < 0.5 &&
                    insReport.AccountResetHistory.Count == 2 &&
                    Math.Abs(insReport.ExpiredUnusedWasteUsd - 10.0) < 0.5 &&
                    insReport.OfficialMassResetCount == 1 &&
                    Math.Abs(insReport.OfficialMassResetBonusUsd - 8.0) < 0.5 &&
                    insReport.AccountResetHistory.Any(r => r.IsGlobalMassReset && r.MassResetAccountCount == 2) &&
                    noCrossAcctCapBleedOk && weeklyBlocks5hOk && pendingDeductOk && cliSwapGuardOk && widgetPerAcctOk && contradictionHealOk && agExportImportOk && widgetPersistOk;

                bool agAcctUsageOk = hookInstallOk && hookExecOk && hookUninstallOk &&
                                     mergedProviderOk && pricingOk && agQuotaInsightOk &&
                                     acctEnriched >= 5 &&
                                     alphaTokens == (1200 + 600 + 350) &&
                                     betaTokens == 2400 &&
                                     hookTokens == 950 &&
                                     ancientUnattributed;

                sb.AppendLine($"hook_elapsed_ms={hookSw.ElapsedMilliseconds};hookInstallOk={hookInstallOk};hookExecOk={hookExecOk};hookUninstallOk={hookUninstallOk};agQuotaInsightOk={agQuotaInsightOk};acctEnriched={acctEnriched};alpha={alphaTokens};beta={betaTokens};hookTok={hookTokens};ancientUnattr={ancientUnattributed}");
                sb.AppendLine($"usage_accuracy_probe=ok;codexOk={codexOk};claudeOk={claudeOk};piOk={piOk};ocOk={ocOk};gemOk={gemOk};dshOk={dshOk};agOk={agOk};agDbOk={agDbOk};mergeOk={mergeOk};stepModelOk={stepModelOk};modelDrawerOk={modelDrawerOk};widgetStatsOk={widgetStatsOk};agCredSyncOk={agCredSyncOk};agPoolSkipOk={agPoolSkipOk};agAcctUsageOk={agAcctUsageOk}");
            }
            catch (Exception ex)
            {
                sb.AppendLine("usage_accuracy_probe_err=" + ex.Message);
            }
            finally
            {
                UsageScanner.Reset();
                Environment.SetEnvironmentVariable("APISWITCH_APPDATA", prevAppData);
                AppSettingsService.Reload();
                UsagePricingService.Reload();
                Services.AgQuotaAnalyticsService.ResetCache();
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("pd_dialog_probe_err=" + ex.Message);
        }

        File.WriteAllText(Path.Combine(Path.GetTempPath(), "apiswitch-selftest.txt"), sb.ToString());
    }

    /// <summary>诊断模式：对指定邮箱的存档账号执行一次真实激活，输出可用模型与结果。</summary>
    static void RunActivate(string email)
    {
        // 在后台线程执行，避免阻塞 STA 调度线程导致异步续延死锁
        var sb = new StringBuilder();
        try
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                var inner = new StringBuilder();
                try
                {
                    var profiles = ProfileStore.Load();
                    var p = profiles.FirstOrDefault(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
                    if (p == null)
                    {
                        inner.AppendLine("profile-not-found");
                    }
                    else
                    {
                        inner.AppendLine("email=" + p.Email);
                        var tokenOk = AgQuotaService.EnsureFreshTokenAsync(p).GetAwaiter().GetResult();
                        inner.AppendLine("token_ok=" + tokenOk);
                        if (tokenOk && !string.IsNullOrEmpty(p.AccessToken))
                        {
                            var models = AgQuotaService.FetchAvailableModelNamesAsync(p, p.AccessToken).GetAwaiter().GetResult();
                            inner.AppendLine("available_models_count=" + models.Count);
                            inner.AppendLine("available_models=" + string.Join(", ", models));
                            inner.AppendLine("gemini_candidates=" + string.Join(", ", AgQuotaService.ResolveGeminiModels(models)));
                            inner.AppendLine("claude_candidates=" + string.Join(", ", AgQuotaService.ResolveClaudeModels(models)));
                        }
                        var (ok, latency, msg, rateLimited) = AgQuotaService.ActivateAccountQuotaAsync(p).GetAwaiter().GetResult();
                        inner.AppendLine("activate_ok=" + ok);
                        inner.AppendLine("activate_rate_limited=" + rateLimited);
                        inner.AppendLine("activate_latency_ms=" + latency);
                        inner.AppendLine("activate_message=" + msg);
                        inner.AppendLine("exhausted_reset_utc=" + (p.QuotaExhaustedResetAt?.ToString("O") ?? "-"));
                    }
                }
                catch (Exception ex)
                {
                    inner.AppendLine("activate_err=" + ex);
                }
                sb.Append(inner);
            }).Wait(TimeSpan.FromMinutes(3));
        }
        catch (Exception ex)
        {
            sb.AppendLine("activate_outer_err=" + ex.Message);
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "apiswitch-activate.txt"), sb.ToString());
    }

    /// <summary>
    /// 回填历史用量数据：备份 usage.db → 清空事件表 → 全量重扫本地会话日志。
    /// 用于缓存/耗时/首字指标上线后补齐老数据——增量扫描按字节偏移推进，
    /// 不会重读已消费的文件，老行里的新字段会永远是 0。
    /// 报告写入 %TEMP%\apiswitch-backfill.txt。
    /// </summary>
    static void RunBackfillUsage()
    {
        var sb = new StringBuilder();
        try
        {
            sb.AppendLine($"start={DateTime.Now:O}");
            var result = UsageScanner.BackfillAll();
            var (total, withCache, withTiming) = UsageStorage.CountPerfRows();
            sb.AppendLine($"backup={result.BackupPath ?? "(none)"}");
            sb.AppendLine($"written={result.Written}");
            sb.AppendLine($"total_rows={total}");
            sb.AppendLine($"rows_with_cache={withCache}");
            sb.AppendLine($"rows_with_timing={withTiming}");
        }
        catch (Exception ex)
        {
            sb.AppendLine("error=" + ex);
        }
        var outPath = Path.Combine(Path.GetTempPath(), "apiswitch-backfill.txt");
        File.WriteAllText(outPath, sb.ToString());
        try { Console.WriteLine(sb.ToString()); } catch { }
    }

    static void RunProbe()
    {        var sb = new StringBuilder();
        var db = AgPaths.FindStateDb();
        sb.AppendLine("db=" + (db ?? "null"));
        sb.AppendLine("exe=" + (AgPaths.FindIdeExecutable() ?? "null"));
        sb.AppendLine("running=" + AgProcess.IsRunning());
        if (db != null)
        {
            try
            {
                var auth = AgDb.ReadAuth(db);
                foreach (var kv in auth) sb.AppendLine($"key={kv.Key} len={kv.Value.Length}");
                auth.TryGetValue(AgState.KeyUserStatus, out var us);
                auth.TryGetValue(AgState.KeyOauthToken, out var ot);
                var email = AgState.ExtractEmail(us);
                sb.AppendLine("email=" + (email ?? "null"));
                sb.AppendLine("plan=" + (AgState.ExtractPlan(us) ?? "null"));
                sb.AppendLine("authState=" + (AgState.ExtractAuthState(ot, email) ?? "null"));
            }
            catch (Exception ex)
            {
                sb.AppendLine("error=" + ex.Message);
            }
        }
        foreach (var p in ProfileStore.Load())
            sb.AppendLine($"profile={p.Email} plan={p.Plan} at={p.CapturedAtUtc:o} keys={p.Values.Count}");
        try
        {
            sb.AppendLine("claude_settings=" + ClaudeCli.SettingsPath);
            sb.AppendLine("claude_current=" + (ClaudeCli.CurrentBaseUrl() ?? "official"));
            sb.AppendLine("codex_current=" + (CodexCli.CurrentProviderId() ?? "official"));
            sb.AppendLine("desktop_config=" + ClaudeDesktopCli.ConfigPath);
            sb.AppendLine("desktop_current=" + (ClaudeDesktopCli.CurrentGatewayUrl() ?? "official"));
            sb.AppendLine("opencode_config=" + OpenCodeCli.ConfigPath);
            sb.AppendLine("opencode_current=" + (OpenCodeCli.CurrentModel() ?? "unset"));
            sb.AppendLine("opencode_providers_live=" + OpenCodeCli.ProviderIds().Count);
            if (PiCli.IsInstalled)
            {
                var (pp, pm) = PiCli.CurrentDefaults();
                sb.AppendLine("pi_defaults=" + (pp ?? "-") + " / " + (pm ?? "-"));
                sb.AppendLine("pi_auth_providers=" + PiCli.AuthProviders().Count);
            }
            else sb.AppendLine("pi=not-installed");
            sb.AppendLine("pi_snapshots=" + CliStore.LoadPi().Count);
            sb.AppendLine("claude_providers=" + CliStore.LoadClaude().Count);
            sb.AppendLine("desktop_providers=" + CliStore.LoadClaudeDesktop().Count);
            sb.AppendLine("codex_providers=" + CliStore.LoadCodex().Count);
            if (CcSwitchImport.IsAvailable)
            {
                var items = CcSwitchImport.Load();
                sb.AppendLine("cc_import_items=" + items.Count);
                foreach (var g in items.GroupBy(i => i.AppType))
                    sb.AppendLine($"  cc[{g.Key}]={g.Count()} e.g. {g.First().Name} -> {g.First().Summary} official={g.First().IsOfficial}");
            }
            else sb.AppendLine("cc_import_items=db-missing");
        }
        catch (Exception ex)
        {
            sb.AppendLine("cli_error=" + ex.Message);
        }
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "apiswitch-probe.txt"), sb.ToString());
    }
}
