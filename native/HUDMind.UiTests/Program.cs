using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using HUDMind.Core.Community;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using HUDMind.Core.Security;
using HUDMind.Windows.Security;

namespace HUDMind.UiTests;

/// <summary>
/// Full desktop End-to-End (E2E) UI Automation test suite for the real HUDMind.Native.exe WPF binary.
/// Uses built-in .NET 9 System.Windows.Automation + Win32 with zero external NuGet dependencies
/// and runs inside an isolated temporary workspace (--data-dir) so user config is never touched.
/// </summary>
internal static class Program
{
    private static int Main()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hudmind-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var exePath = UiAutomationDriver.LocateAppExecutable();
        var exeVerInfo = FileVersionInfo.GetVersionInfo(exePath);
        var expectedAppVersion = $"{exeVerInfo.ProductMajorPart}.{exeVerInfo.ProductMinorPart}.{exeVerInfo.ProductBuildPart}";
        Process? primaryProc = null;

        var results = new List<(string Name, bool Passed, string? Error)>();

        void RunStep(string name, Action body)
        {
            try
            {
                body();
                Console.WriteLine($"[PASS] {name}");
                results.Add((name, true, null));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
                Console.WriteLine($"::error title=HUDMind.UiTests::{name}: {ex.Message.Replace("\r", " ").Replace("\n", " ")}");
                results.Add((name, false, ex.ToString()));
                throw;
            }
        }

        try
        {
            Console.WriteLine("=== HUDMind.UiTests (.NET 9 WPF UI Automation E2E Suite) ===");
            Console.WriteLine($"Target Binary: {exePath}");

            AutomationElement mainWin = null!;
            int pid = 0;

            RunStep("E1. Cold start -> 3-step First-Run Wizard -> Overlay Preview & Profile Rename", () =>
            {
                primaryProc = UiAutomationDriver.LaunchIsolatedApp(exePath, tempRoot);
                pid = primaryProc.Id;

                mainWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindMainWindow", timeoutMs: 20000);
                var wizardWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindWizardDialog", mainWin, timeoutMs: 15000);

                var stepTitle = UiAutomationDriver.WaitForElement(wizardWin, "LblWizardStepTitle");
                UiAutomationDriver.WaitForNonEmptyText(stepTitle, t => t.Contains("1"), "Wizard Step 1 header");

                var txtDisplay = UiAutomationDriver.WaitForElement(wizardWin, "TxtWizardDisplayName");
                UiAutomationDriver.SetText(txtDisplay, "E2eCaptain");

                var btnNext = UiAutomationDriver.WaitForElement(wizardWin, "BtnWizardNext");
                UiAutomationDriver.Invoke(btnNext);

                UiAutomationDriver.WaitForNonEmptyText(stepTitle, t => t.Contains("2"), "Wizard Step 2 header");
                UiAutomationDriver.Invoke(btnNext);

                UiAutomationDriver.WaitForNonEmptyText(stepTitle, t => t.Contains("3"), "Wizard Step 3 header");
                var btnTestHud = UiAutomationDriver.WaitForElement(wizardWin, "BtnWizardTestHud");
                UiAutomationDriver.Invoke(btnTestHud);

                var overlayWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindOverlayWindow", timeoutMs: 8000);
                var bounds = overlayWin.Current.BoundingRectangle;
                UiAutomationDriver.AssertTrue(
                    !bounds.IsEmpty && bounds.Width > 100 && bounds.Height > 25,
                    $"Expected visible OverlayWindow bounds, got {bounds}");

                UiAutomationDriver.Invoke(btnNext);
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindWizardDialog", mainWin);

                var activeUser = UiAutomationDriver.WaitForElement(mainWin, "TxtActiveUserName");
                UiAutomationDriver.WaitForNonEmptyText(
                    activeUser,
                    t => string.Equals(t.Trim(), "E2eCaptain", StringComparison.Ordinal),
                    "MainWindow active profile name after wizard");
            });

            RunStep("E2. Navigate across all 5 sidebar modules (Observer, AI Providers, Games, History, Settings)", () =>
            {
                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavAccounts"));
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnOpenRouterPkce");
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnAddAccount");

                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavGames"));
                _ = UiAutomationDriver.WaitForElement(mainWin, "CmbRulesGame");
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnSaveRules");

                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavHistory"));
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnRefreshHistory");
                _ = UiAutomationDriver.WaitForElement(mainWin, "TxtHistoryReviewViewer");

                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavSettings"));
                _ = UiAutomationDriver.WaitForElement(mainWin, "CmbLanguage");
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnWhatsNew");
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnDiagnostics");
                _ = UiAutomationDriver.WaitForElement(mainWin, "BtnSaveConfig");
            });

            RunStep("E3. Live ES <-> EN ResourceDictionary UI switch without restart & Settings save", () =>
            {
                var navCoach = UiAutomationDriver.WaitForElement(mainWin, "NavCoach");
                var navSettings = UiAutomationDriver.WaitForElement(mainWin, "NavSettings");
                var cmbLang = UiAutomationDriver.WaitForElement(mainWin, "CmbLanguage");

                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbLang, "English");

                UiAutomationDriver.WaitForNonEmptyText(navCoach, t => t.Contains("Observer"), "English NavCoach label");
                UiAutomationDriver.WaitForNonEmptyText(navSettings, t => t.Contains("Voice & Settings"), "English NavSettings label");
                var btnDiagEn = UiAutomationDriver.WaitForElement(mainWin, "BtnDiagnostics");
                UiAutomationDriver.WaitForNonEmptyText(btnDiagEn, t => t.Contains("Diagnostics"), "English Diagnostics button");
                var btnWhatsNewEn = UiAutomationDriver.WaitForElement(mainWin, "BtnWhatsNew");
                UiAutomationDriver.WaitForNonEmptyText(btnWhatsNewEn, t => t.Contains("What's New"), "English What's New button");

                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbLang, "Español");
                UiAutomationDriver.WaitForNonEmptyText(navCoach, t => t.Contains("Observador"), "Spanish NavCoach label");
                UiAutomationDriver.WaitForNonEmptyText(btnDiagEn, t => t.Contains("Diagnóstico"), "Spanish Diagnostics button");
                UiAutomationDriver.WaitForNonEmptyText(btnWhatsNewEn, t => t.Contains("Novedades"), "Spanish What's New button");

                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnSaveConfig"));
            });

            RunStep("E4. Open What's New, Health Diagnostics & Profile Manager modals + create isolated profile", () =>
            {
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnWhatsNew"));
                var whatsNewWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindWhatsNewDialog", mainWin);
                UiAutomationDriver.AssertTrue(
                    whatsNewWin.Current.Name.Contains(expectedAppVersion, StringComparison.Ordinal),
                    $"Expected What's New dialog title to mention '{expectedAppVersion}', got '{whatsNewWin.Current.Name}'");
                var bodyEl = UiAutomationDriver.WaitForElement(whatsNewWin, "TxtWhatsNewBody");
                UiAutomationDriver.WaitForNonEmptyText(
                    bodyEl,
                    t => t.Contains(".hudmind", StringComparison.OrdinalIgnoreCase) && t.Contains("WinGet", StringComparison.OrdinalIgnoreCase),
                    $"What's New v{expectedAppVersion} notes");
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(whatsNewWin, "BtnWhatsNewOk"));
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindWhatsNewDialog", mainWin);

                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnDiagnostics"));
                var diagWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindDiagnosticsDialog", mainWin);
                _ = UiAutomationDriver.WaitForElement(diagWin, "BtnDiagnosticsReprobe", timeoutMs: 12000, requireEnabled: true);
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(diagWin, "BtnDiagnosticsClose"));
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindDiagnosticsDialog", mainWin);

                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnManageProfiles"));
                var mgrWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindProfileManagerDialog", mainWin);
                var uniqueIdBox = UiAutomationDriver.WaitForElement(mgrWin, "TxtProfileManagerUniqueId");
                var uniqueIdText = UiAutomationDriver.ReadText(uniqueIdBox);
                UiAutomationDriver.AssertTrue(
                    uniqueIdText.StartsWith("HM-", StringComparison.Ordinal) && uniqueIdText.Length >= 15,
                    $"Expected unique HM-XXXX-XXXX-XXXX identifier, got '{uniqueIdText}'");

                var profileNameInput = UiAutomationDriver.WaitForElement(mgrWin, "TxtProfileManagerName");
                UiAutomationDriver.SetText(profileNameInput, "SquadBeta");
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mgrWin, "BtnProfileManagerCreate"));
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindProfileManagerDialog", mainWin);

                var activeUser = UiAutomationDriver.WaitForElement(mainWin, "TxtActiveUserName");
                UiAutomationDriver.WaitForNonEmptyText(
                    activeUser,
                    t => string.Equals(t.Trim(), "SquadBeta", StringComparison.Ordinal),
                    "Switched active user display name");
            });

            RunStep("E5. Toggle text-only communication & verify 0% GPU OverlayWindow from Settings preview", () =>
            {
                var cmbComm = UiAutomationDriver.WaitForElement(mainWin, "CmbCommModeSettings");
                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbComm, "Solo texto");
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnPreviewOverlay"));

                var overlayWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindOverlayWindow", timeoutMs: 8000);
                var bounds = overlayWin.Current.BoundingRectangle;
                UiAutomationDriver.AssertTrue(
                    !bounds.IsEmpty && bounds.Width > 100 && bounds.Height > 25,
                    $"Expected visible Settings-triggered OverlayWindow, got {bounds}");
            });

            RunStep("E6. Toggle Simple View <-> Advanced View on Observer & verify progressive disclosure + screen-reader live region", () =>
            {
                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavCoach"));
                var btnSimple = UiAutomationDriver.WaitForElement(mainWin, "BtnToggleSimpleMode");
                var liveRegion = UiAutomationDriver.WaitForElement(mainWin, "ScreenReaderLiveRegion", requireEnabled: false);

                // Default starts in Simple View -> advanced power-user selectors hidden
                UiAutomationDriver.WaitForNonEmptyText(btnSimple, t => t.Contains("Vista Simple", StringComparison.OrdinalIgnoreCase), "Initial Simple View label");
                UiAutomationDriver.WaitForElementAbsent(mainWin, "CmbQuickPacing");

                // Switch to Advanced View -> CmbQuickPacing appears & ScreenReaderLiveRegion announces the change
                UiAutomationDriver.Invoke(btnSimple);
                UiAutomationDriver.WaitForNonEmptyText(btnSimple, t => t.Contains("Vista Avanzada", StringComparison.OrdinalIgnoreCase), "Advanced View label");
                _ = UiAutomationDriver.WaitForElement(mainWin, "CmbQuickPacing");
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => t.Contains("Vista Avanzada", StringComparison.OrdinalIgnoreCase), "LiveRegion Advanced announcement");

                // Switch back to Simple View -> CmbQuickPacing collapses cleanly
                UiAutomationDriver.Invoke(btnSimple);
                UiAutomationDriver.WaitForNonEmptyText(btnSimple, t => t.Contains("Vista Simple", StringComparison.OrdinalIgnoreCase), "Restored Simple View label");
                UiAutomationDriver.WaitForElementAbsent(mainWin, "CmbQuickPacing");
            });

            RunStep("E7. Live WCAG 2.1 AA/AAA Contrast Cycling, UI Zoom 115% -> 100%, Spoken UI toggle & disk persistence", () =>
            {
                var btnContrast = UiAutomationDriver.WaitForElement(mainWin, "BtnQuickContrast");
                var liveRegion = UiAutomationDriver.WaitForElement(mainWin, "ScreenReaderLiveRegion", requireEnabled: false);

                // Cycle 1: Modern Dark -> High Contrast Dark (AAA)
                UiAutomationDriver.Invoke(btnContrast);
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => t.Contains("Alto Contraste Oscuro", StringComparison.OrdinalIgnoreCase), "HC Dark live announcement");
                UiAutomationDriver.WaitForNonEmptyText(btnContrast, t => t.Contains("Alto Contraste Oscuro", StringComparison.OrdinalIgnoreCase), "HC Dark accessible name");

                // Cycle 2: High Contrast Dark -> High Contrast Light (AAA)
                UiAutomationDriver.Invoke(btnContrast);
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => t.Contains("Alto Contraste Claro", StringComparison.OrdinalIgnoreCase), "HC Light live announcement");

                // Cycle 3: High Contrast Light -> Modern Dark (AA)
                UiAutomationDriver.Invoke(btnContrast);
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => t.Contains("Oscuro Moderno", StringComparison.OrdinalIgnoreCase), "Modern Dark live announcement");

                // Settings Accessibility card: select HC Dark + 115% UI zoom + toggle ChkSpeakUiAnnouncements
                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavSettings"));
                var cmbTheme = UiAutomationDriver.WaitForElement(mainWin, "CmbUiTheme");
                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbTheme, "Alto Contraste Oscuro");

                var cmbZoom = UiAutomationDriver.WaitForElement(mainWin, "CmbUiFontScale");
                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbZoom, "115%");
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => t.Contains("115%", StringComparison.OrdinalIgnoreCase), "115% zoom live announcement");

                var chkSpeak = UiAutomationDriver.WaitForElement(mainWin, "ChkSpeakUiAnnouncements");
                UiAutomationDriver.ToggleCheckBox(chkSpeak, desiredChecked: true);
                UiAutomationDriver.ToggleCheckBox(chkSpeak, desiredChecked: false);

                // Verify active profile persisted accessibility settings immediately on disk
                var store = new UserProfileStore(tempRoot);
                var idx = store.LoadOrInitialize();
                var activeRepo = new ConfigRepository(store.ResolveWorkspaceRoot(idx.ActiveProfileId), secretProtector: new Win32DpapiSecretProtector());
                var savedCfg = activeRepo.LoadUserConfig();
                UiAutomationDriver.AssertTrue(
                    savedCfg.UiThemeMode == "high_contrast_dark" && Math.Abs(savedCfg.UiFontScale - 1.15) < 0.01 && savedCfg.SimpleUiMode,
                    $"Expected persisted accessibility prefs (theme=high_contrast_dark, scale=1.15, simple=true), got ({savedCfg.UiThemeMode}, {savedCfg.UiFontScale}, {savedCfg.SimpleUiMode})");

                // Restore 100% zoom & Modern Dark so subsequent controls stay comfortably within default viewport
                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbZoom, "100%");
                UiAutomationDriver.SelectComboBoxItemContains(mainWin, pid, cmbTheme, "Oscuro Moderno");
            });

            RunStep("E8. Modular HUD Widgets: Pin custom widget -> Overlay preview -> Remove widget & verify persistence", () =>
            {
                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavSettings"));
                var txtTitle = UiAutomationDriver.WaitForElement(mainWin, "TxtWidgetTitle");
                var txtBody = UiAutomationDriver.WaitForElement(mainWin, "TxtWidgetBody");
                UiAutomationDriver.SetText(txtTitle, "E2E Boost Goal");
                UiAutomationDriver.SetText(txtBody, "Rotate back post under 30 boost");
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnAddOverlayWidget"));

                var lstWidgets = UiAutomationDriver.WaitForElement(mainWin, "LstOverlayWidgets");
                _ = UiAutomationDriver.WaitForListItemMatching(lstWidgets, "E2E Boost Goal", selectItem: true);

                var store = new UserProfileStore(tempRoot);
                var idx = store.LoadOrInitialize();
                var activeRepo = new ConfigRepository(store.ResolveWorkspaceRoot(idx.ActiveProfileId), secretProtector: new Win32DpapiSecretProtector());
                UiAutomationDriver.AssertTrue(
                    activeRepo.LoadUserConfig().OverlayWidgets.Any(w => w.Title.Contains("E2E Boost Goal", StringComparison.Ordinal)),
                    "Pinned HUD widget was not persisted to user_config.json");

                // Preview overlay with pinned widget active
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnPreviewOverlay"));
                var overlayWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindOverlayWindow", timeoutMs: 8000);
                UiAutomationDriver.AssertTrue(!overlayWin.Current.BoundingRectangle.IsEmpty, "OverlayWindow failed to render with pinned HUD widget");

                // Remove widget cleanly and confirm persistence
                _ = UiAutomationDriver.WaitForListItemMatching(lstWidgets, "E2E Boost Goal", selectItem: true);
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnDeleteOverlayWidget"));
                Thread.Sleep(250);
                UiAutomationDriver.AssertTrue(
                    !activeRepo.LoadUserConfig().OverlayWidgets.Any(w => w.Title.Contains("E2E Boost Goal", StringComparison.Ordinal)),
                    "Deleted HUD widget still present in user_config.json");
            });

            RunStep("E9. Community Pack Hub (.hudpack) modal: pre-installed pack discovery, SHA-256 specs & safe close", () =>
            {
                // Export & install a signed declarative .hudpack into the active profile before opening the Hub modal
                var store = new UserProfileStore(tempRoot);
                var idx = store.LoadOrInitialize();
                var activeRepo = new ConfigRepository(store.ResolveWorkspaceRoot(idx.ActiveProfileId), secretProtector: new Win32DpapiSecretProtector());
                var packFile = Path.Combine(tempRoot, "e2e_rl_community.hudpack");
                var (okExp, errExp, packSha) = CommunityPackCodec.ExportPack(
                    new CommunityPackManifest
                    {
                        PackId = "e2e_rl_community",
                        Name = "E2E Rocket League Kickoff Pack",
                        GameId = "rocket_league",
                        Version = "1.0.0",
                        Author = "E2EBot",
                        Description = "Verified declarative kickoff pack for UI E2E.",
                        HardwareRequirements = "0% GPU"
                    },
                    new CommunityPackContents(KnowledgeBaseMarkdown: "## E2E Kickoff\n- Stay goal-side on kickoff recovery."),
                    packFile);
                UiAutomationDriver.AssertTrue(okExp, $"Failed exporting E2E .hudpack: {errExp}");
                var validatedPack = CommunityPackCodec.InspectAndValidateFile(packFile, packSha);
                UiAutomationDriver.AssertTrue(validatedPack.IsValid, $"Failed validating E2E .hudpack: {validatedPack.ErrorMessage}");
                var (okInst, errInst, _) = CommunityPackCodec.InstallValidatedPack(validatedPack, activeRepo);
                UiAutomationDriver.AssertTrue(okInst, $"Failed installing E2E .hudpack: {errInst}");

                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavGames"));
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnOpenCommunityHub"));

                var hubWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindCommunityHubDialog", mainWin, timeoutMs: 12000);
                var lstPacks = UiAutomationDriver.WaitForElement(hubWin, "LstCommunityHubPacks");
                _ = UiAutomationDriver.WaitForListItemMatching(lstPacks, "E2E Rocket League Kickoff Pack", selectItem: true, timeoutMs: 10000);

                var txtSpecs = UiAutomationDriver.WaitForElement(hubWin, "TxtCommunityHubSpecs");
                UiAutomationDriver.WaitForNonEmptyText(
                    txtSpecs,
                    t => t.Contains("e2e_rl_community", StringComparison.OrdinalIgnoreCase) && t.Contains("0% GPU", StringComparison.OrdinalIgnoreCase),
                    "Community Hub selected pack specs");

                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(hubWin, "BtnCommunityHubClose"));
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindCommunityHubDialog", mainWin);
            });

            RunStep("E10. Custom Game Rules persistence & History Dashboard refresh", () =>
            {
                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavGames"));
                var txtRules = UiAutomationDriver.WaitForElement(mainWin, "TxtCustomRules");
                UiAutomationDriver.SetText(txtRules, "- E2E Rule: Call out low boost rotations immediately.");
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnSaveRules"));

                var liveRegion = UiAutomationDriver.WaitForElement(mainWin, "ScreenReaderLiveRegion", requireEnabled: false);
                UiAutomationDriver.WaitForNonEmptyText(liveRegion, t => !string.IsNullOrWhiteSpace(t), "Rules saved live announcement");

                UiAutomationDriver.SelectRadioOrTab(UiAutomationDriver.WaitForElement(mainWin, "NavHistory"));
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(mainWin, "BtnRefreshHistory"));
                var rollingDetails = UiAutomationDriver.WaitForElement(mainWin, "TxtHistoryRollingDetails", requireEnabled: false);
                UiAutomationDriver.WaitForNonEmptyText(rollingDetails, t => t.Length > 10, "History rolling trend text");
            });

            RunStep("E11. Two-process single-instance Named Pipe IMPORT:<.hudmind> -> AES-256-GCM decrypt dialog", () =>
            {
                var fixtureWorkspace = Path.Combine(tempRoot, "fixture-export-source");
                Directory.CreateDirectory(Path.Combine(fixtureWorkspace, "config"));
                Directory.CreateDirectory(Path.Combine(fixtureWorkspace, "profiles"));
                var fixtureRepo = new ConfigRepository(fixtureWorkspace, secretProtector: new Win32DpapiSecretProtector());
                fixtureRepo.EnsureDefaultProfilesSeeded();
                var restoredConfig = new UserConfig
                {
                    HasCompletedOnboarding = true,
                    LastSeenAppVersion = expectedAppVersion,
                    TextLanguage = "es",
                    VoiceLanguage = "es",
                    CheckUpdatesOnStartup = false,
                    CommunicationMode = "text_only",
                    EnableOverlay = true
                };
                fixtureRepo.SaveUserConfig(restoredConfig);

                const string archivePass = "E2ePass#2026";
                var bundleBytes = ProfileArchiveCodec.ExportBundle(
                    fixtureRepo,
                    archivePass,
                    includeApiAccounts: false,
                    profileMetadata: new UserProfileRecord
                    {
                        DisplayName = "RestoredChampion",
                        AvatarBadge = "🏆",
                        AccentHex = "#F59E0B",
                        FavoriteGameId = "rocket_league"
                    });
                var archivePath = Path.Combine(tempRoot, "champion-backup.hudmind");
                File.WriteAllBytes(archivePath, bundleBytes);

                using var secondProc = UiAutomationDriver.LaunchIsolatedApp(exePath, tempRoot, archivePath);
                UiAutomationDriver.AssertTrue(
                    secondProc.WaitForExit(12000) && secondProc.ExitCode == 0,
                    $"Second single-instance launcher did not exit cleanly (HasExited={secondProc.HasExited})");

                var pwdWin = UiAutomationDriver.WaitForWindow(pid, "HUDMindPassphraseDialog", mainWin, timeoutMs: 12000);
                var pwdBox = UiAutomationDriver.WaitForElement(pwdWin, "PwdArchivePassphrase");
                UiAutomationDriver.TypeUnicodeIntoPasswordControl(pwdWin, pwdBox, pid, archivePass);
                UiAutomationDriver.Invoke(UiAutomationDriver.WaitForElement(pwdWin, "BtnArchivePassphraseOk"));
                UiAutomationDriver.WaitUntilWindowGone(pid, "HUDMindPassphraseDialog", mainWin, timeoutMs: 12000);

                var activeUser = UiAutomationDriver.WaitForElement(mainWin, "TxtActiveUserName");
                UiAutomationDriver.WaitForNonEmptyText(
                    activeUser,
                    t => string.Equals(t.Trim(), "RestoredChampion", StringComparison.Ordinal),
                    "Restored backup active profile display name");
            });

            RunStep("E12. Graceful WindowPattern.Close() & full on-disk persistence without crash logs", () =>
            {
                UiAutomationDriver.CloseWindow(mainWin);
                UiAutomationDriver.AssertTrue(
                    primaryProc!.WaitForExit(15000),
                    "HUDMind.Native.exe did not close within 15s after WindowPattern.Close()");
                UiAutomationDriver.AssertTrue(
                    primaryProc.ExitCode == 0,
                    $"Expected exit code 0 on graceful close, got {primaryProc.ExitCode}");

                var userStore = new UserProfileStore(tempRoot);
                var idx = userStore.LoadOrInitialize();
                UiAutomationDriver.AssertTrue(
                    idx.Profiles.Count == 2,
                    $"Expected 2 isolated user profiles (E2eCaptain + RestoredChampion), found {idx.Profiles.Count}");

                var active = idx.Profiles.First(p => p.ProfileId == idx.ActiveProfileId);
                UiAutomationDriver.AssertTrue(
                    string.Equals(active.DisplayName, "RestoredChampion", StringComparison.Ordinal),
                    $"Expected persisted active profile 'RestoredChampion', got '{active.DisplayName}'");

                var repo = new ConfigRepository(
                    userStore.ResolveWorkspaceRoot(active.ProfileId),
                    secretProtector: new Win32DpapiSecretProtector());
                var cfg = repo.LoadUserConfig();
                UiAutomationDriver.AssertTrue(cfg.HasCompletedOnboarding, "Expected HasCompletedOnboarding=true persisted.");
                UiAutomationDriver.AssertTrue(
                    string.Equals(cfg.LastSeenAppVersion, expectedAppVersion, StringComparison.Ordinal),
                    $"Expected LastSeenAppVersion='{expectedAppVersion}', got '{cfg.LastSeenAppVersion}'");
                UiAutomationDriver.AssertTrue(
                    cfg.WindowWidth is >= 920,
                    $"Expected persisted WindowWidth >= 920, got {cfg.WindowWidth}");

                var seededProfiles = Directory.GetDirectories(repo.ProfilesDir);
                UiAutomationDriver.AssertTrue(
                    seededProfiles.Length >= 7,
                    $"Expected >= 7 seeded game profiles from vault, found {seededProfiles.Length}");

                var logsDir = Path.Combine(tempRoot, "logs");
                if (Directory.Exists(logsDir))
                {
                    var crashLogs = Directory.GetFiles(logsDir, "crash-*.log");
                    UiAutomationDriver.AssertTrue(
                        crashLogs.Length == 0,
                        $"Unexpected crash logs created: {string.Join(", ", crashLogs)}");
                }
            });

            Console.WriteLine();
            Console.WriteLine($"UI E2E SUITE RESULT: {results.Count(r => r.Passed)} passed, {results.Count(r => !r.Passed)} failed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FATAL UI E2E FAILURE: {ex}");
            Console.WriteLine($"UI E2E SUITE RESULT: {results.Count(r => r.Passed)} passed, {results.Count(r => !r.Passed) + (results.Any(r => !r.Passed) ? 0 : 1)} failed.");
            return 1;
        }
        finally
        {
            try
            {
                if (primaryProc is not null && !primaryProc.HasExited)
                    primaryProc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore cleanup kill races
            }
            primaryProc?.Dispose();

            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup
            }
        }
    }
}
