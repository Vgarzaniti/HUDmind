using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using HUDMind.App.Services;
using HUDMind.Core.Community;
using HUDMind.Core.Config;
using HUDMind.Core.Models;
using Microsoft.Win32;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace HUDMind.App.Controls;

/// <summary>
/// Zero-GPU native WPF dialog for browsing, rating (👍/👎 via GitHub), importing, exporting,
/// and installing verified declarative <c>.hudpack</c> community coaching cartridges &amp; ONNX models.
/// </summary>
public static class CommunityHubDialog
{
    private sealed class PackRowView
    {
        public required CommunityHubEntry Entry { get; init; }
        public bool IsInstalled { get; set; }
        public string DisplayLine =>
            $"{(Entry.Verified ? "✓ " : "")}{(IsInstalled ? "[INSTALADO] " : "")}{Entry.Name} v{Entry.Version}  ·  {Entry.GameId}  ·  👍 {Entry.LikesCount}  👎 {Entry.DislikesCount}";
        public override string ToString() => DisplayLine;
    }

    public static void ShowDialog(
        Window? owner,
        ConfigRepository repo,
        IReadOnlyList<GameProfile> profiles,
        string? initialGameId,
        Action onPacksChanged)
    {
        bool isEn = AppLocalizationService.IsEnglish;
        var win = new Window
        {
            Title = isEn ? "HUDMind Community Pack & Model Hub (.hudpack)" : "HUDMind Community Hub — Packs y Modelos (.hudpack)",
            Width = 820,
            Height = 580,
            MinWidth = 720,
            MinHeight = 500,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
            Background = ThemeBrush("BgRoot", "#080E17"),
            Foreground = ThemeBrush("FgText", "#F8FAFC"),
            ResizeMode = ResizeMode.CanResize
        };
        AutomationProperties.SetAutomationId(win, "HUDMindCommunityHubDialog");

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top bar: filter + refresh + local import + export/share
        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var leftFilters = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        leftFilters.Children.Add(new TextBlock
        {
            Text = isEn ? "Game:" : "Juego:",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ThemeBrush("FgMuted", "#B2C5D8"),
            Margin = new Thickness(0, 0, 6, 0)
        });

        var cmbFilter = new System.Windows.Controls.ComboBox { Width = 175, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(cmbFilter, "CmbCommunityHubGameFilter");
        cmbFilter.Items.Add(new ComboBoxItem { Content = isEn ? "All Games" : "Todos los juegos", Tag = "all" });
        foreach (var p in profiles.OrderBy(p => p.Manifest.DisplayName, StringComparer.OrdinalIgnoreCase))
            cmbFilter.Items.Add(new ComboBoxItem { Content = p.Manifest.DisplayName, Tag = p.Manifest.GameId });
        cmbFilter.SelectedIndex = 0;
        leftFilters.Children.Add(cmbFilter);

        var btnRefresh = MakeButton(isEn ? "🔄 Refresh Hub" : "🔄 Actualizar Hub", "#1E3A5F");
        AutomationProperties.SetAutomationId(btnRefresh, "BtnCommunityHubRefresh");
        leftFilters.Children.Add(btnRefresh);

        var rightTools = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        DockPanel.SetDock(rightTools, Dock.Right);
        var btnImportLocal = MakeButton(isEn ? "📦 Import .hudpack" : "📦 Importar .hudpack", "#1E3A5F");
        AutomationProperties.SetAutomationId(btnImportLocal, "BtnCommunityHubImport");
        var btnExportShare = MakeButton(isEn ? "🚀 Export & Publish Pack" : "🚀 Exportar y Subir Pack", "#0F766E");
        AutomationProperties.SetAutomationId(btnExportShare, "BtnCommunityHubExport");
        btnImportLocal.Margin = new Thickness(0, 0, 8, 0);
        rightTools.Children.Add(btnImportLocal);
        rightTools.Children.Add(btnExportShare);

        topBar.Children.Add(rightTools);
        topBar.Children.Add(leftFilters);
        Grid.SetRow(topBar, 0);
        root.Children.Add(topBar);

        // Center split: Left list, Right detailed specs & actions
        var centerGrid = new Grid();
        centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

        var listBorder = new Border
        {
            Background = ThemeBrush("BgCard", "#111C2B"),
            BorderBrush = ThemeBrush("BorderDark", "#243B55"),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8)
        };
        var lstPacks = new System.Windows.Controls.ListBox
        {
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ThemeBrush("FgText", "#F8FAFC"),
            DisplayMemberPath = nameof(PackRowView.DisplayLine)
        };
        AutomationProperties.SetAutomationId(lstPacks, "LstCommunityHubPacks");
        listBorder.Child = lstPacks;
        Grid.SetColumn(listBorder, 0);
        centerGrid.Children.Add(listBorder);

        var detailBorder = new Border
        {
            Background = ThemeBrush("BgCard", "#111C2B"),
            BorderBrush = ThemeBrush("BorderDark", "#243B55"),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12)
        };
        var detailGrid = new Grid();
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        detailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var txtSpecs = new System.Windows.Controls.TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = ThemeBrush("BgWell", "#070C14"),
            Foreground = ThemeBrush("FgText", "#F8FAFC"),
            BorderBrush = ThemeBrush("BorderDark", "#243B55"),
            Padding = new Thickness(8),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 11.5,
            Text = isEn
                ? "Select a community pack or model to inspect its specifications, SHA-256 checksum, hardware requirements, and 👍/👎 community votes."
                : "Selecciona un pack o modelo comunitario para ver sus especificaciones, hash SHA-256, requisitos de hardware y votos 👍/👎 de la comunidad."
        };
        AutomationProperties.SetAutomationId(txtSpecs, "TxtCommunityHubSpecs");
        Grid.SetRow(txtSpecs, 0);
        detailGrid.Children.Add(txtSpecs);

        var actionPanel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var btnInstall = MakeButton(isEn ? "⬇ Install Pack" : "⬇ Instalar Pack", "#0369A1");
        AutomationProperties.SetAutomationId(btnInstall, "BtnCommunityHubInstall");
        var btnUninstall = MakeButton(isEn ? "🗑 Uninstall" : "🗑 Desinstalar", "#7F1D1D");
        AutomationProperties.SetAutomationId(btnUninstall, "BtnCommunityHubUninstall");
        var btnVote = MakeButton(isEn ? "👍 / 👎 Vote & Specs on GitHub" : "👍 / 👎 Votar y Opinar en GitHub", "#334155");
        AutomationProperties.SetAutomationId(btnVote, "BtnCommunityHubVote");
        btnInstall.Margin = new Thickness(0, 0, 8, 6);
        btnUninstall.Margin = new Thickness(0, 0, 8, 6);
        btnVote.Margin = new Thickness(0, 0, 0, 6);
        btnInstall.IsEnabled = false;
        btnUninstall.IsEnabled = false;
        btnVote.IsEnabled = false;
        actionPanel.Children.Add(btnInstall);
        actionPanel.Children.Add(btnUninstall);
        actionPanel.Children.Add(btnVote);
        Grid.SetRow(actionPanel, 1);
        detailGrid.Children.Add(actionPanel);
        detailBorder.Child = detailGrid;
        Grid.SetColumn(detailBorder, 2);
        centerGrid.Children.Add(detailBorder);

        Grid.SetRow(centerGrid, 1);
        root.Children.Add(centerGrid);

        // Footer status + close
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var btnClose = MakeButton(isEn ? "Close" : "Cerrar", "#1E293B");
        AutomationProperties.SetAutomationId(btnClose, "BtnCommunityHubClose");
        DockPanel.SetDock(btnClose, Dock.Right);
        btnClose.Click += (_, _) => win.Close();
        var lblStatus = new TextBlock
        {
            Text = isEn
                ? "🛡 Zero executable code policy: only verified declarative .json/.md/.onnx assets allowed (ISO/IEC 27034)."
                : "🛡 Política cero código ejecutable: solo assets declarativos .json/.md/.onnx verificados por SHA-256 (ISO/IEC 27034).",
            Foreground = ThemeBrush("FgMuted", "#B2C5D8"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        AutomationProperties.SetAutomationId(lblStatus, "LblCommunityHubStatus");
        footer.Children.Add(btnClose);
        footer.Children.Add(lblStatus);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        win.Content = root;

        using var hubClient = new GitHubCommunityHubClient();
        using var dialogCts = new CancellationTokenSource();
        bool dialogClosed = false;
        win.Closed += (_, _) =>
        {
            dialogClosed = true;
            try { dialogCts.Cancel(); } catch { }
        };
        List<CommunityHubEntry> loadedEntries = BuildBundledFallbackEntries();

        void RenderFilteredList()
        {
            if (dialogClosed)
                return;

            var prevSelected = lstPacks.SelectedItem as PackRowView;
            string? prevGameId = prevSelected?.Entry.GameId;
            string? prevPackId = prevSelected?.Entry.PackId;

            string filterGame = (cmbFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
            var installedIds = CommunityPackCodec.ListInstalledPacks(repo)
                .Select(p => $"{p.Manifest.GameId}:{p.Manifest.PackId}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Include locally installed custom packs that may not be in the remote catalog yet
            var merged = new List<CommunityHubEntry>(loadedEntries);
            foreach (var inst in CommunityPackCodec.ListInstalledPacks(repo))
            {
                if (!merged.Any(e => string.Equals(e.PackId, inst.Manifest.PackId, StringComparison.OrdinalIgnoreCase) &&
                                     string.Equals(e.GameId, inst.Manifest.GameId, StringComparison.OrdinalIgnoreCase)))
                {
                    merged.Add(new CommunityHubEntry
                    {
                        PackId = inst.Manifest.PackId,
                        Name = inst.Manifest.Name,
                        GameId = inst.Manifest.GameId,
                        PackKind = inst.Manifest.PackKind,
                        Version = inst.Manifest.Version,
                        Author = inst.Manifest.Author,
                        Description = inst.Manifest.Description,
                        TargetRankTier = inst.Manifest.TargetRankTier,
                        TargetResolution = inst.Manifest.TargetResolution,
                        HardwareRequirements = inst.Manifest.HardwareRequirements,
                        Language = inst.Manifest.Language,
                        Tags = inst.Manifest.Tags,
                        ModelSpecs = inst.Manifest.ModelSpecs
                    });
                }
            }

            var rows = merged
                .Where(e => filterGame == "all" || string.Equals(e.GameId, filterGame, StringComparison.OrdinalIgnoreCase))
                .Select(e => new PackRowView
                {
                    Entry = e,
                    IsInstalled = installedIds.Contains($"{e.GameId}:{e.PackId}")
                })
                .ToList();

            lstPacks.ItemsSource = rows;
            if (rows.Count > 0)
            {
                int restoreIdx = (!string.IsNullOrWhiteSpace(prevPackId) && !string.IsNullOrWhiteSpace(prevGameId))
                    ? rows.FindIndex(r =>
                        string.Equals(r.Entry.GameId, prevGameId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.Entry.PackId, prevPackId, StringComparison.OrdinalIgnoreCase))
                    : -1;
                lstPacks.SelectedIndex = restoreIdx >= 0 ? restoreIdx : 0;
            }
        }

        void UpdateSelectedDetails()
        {
            if (lstPacks.SelectedItem is not PackRowView row)
            {
                btnInstall.IsEnabled = false;
                btnUninstall.IsEnabled = false;
                btnVote.IsEnabled = false;
                return;
            }

            var e = row.Entry;
            var lines = new List<string>
            {
                $"{e.Name}  (v{e.Version})  {(e.Verified ? "✓ VERIFIED" : "COMMUNITY")}",
                $"ID: {e.PackId}  |  Game: {e.GameId}  |  Kind: {e.PackKind}",
                $"Author: {e.Author}  |  Lang: {e.Language}",
                $"Target Rank: {e.TargetRankTier}  |  Resolution: {e.TargetResolution}",
                $"Hardware: {e.HardwareRequirements}",
                $"Votes: 👍 {e.LikesCount}   👎 {e.DislikesCount}   💬 {e.CommentsCount}",
                $"Tags: {(e.Tags.Count > 0 ? string.Join(", ", e.Tags) : "—")}",
                string.Empty,
                e.Description
            };

            if (e.ModelSpecs is not null)
            {
                lines.Add(string.Empty);
                lines.Add($"[Trained Model Specs] Format={e.ModelSpecs.Format} | File={e.ModelSpecs.FileName} | Input={e.ModelSpecs.InputShape} | Samples={e.ModelSpecs.TrainedSamples} | License={e.ModelSpecs.License}");
            }

            if (!string.IsNullOrWhiteSpace(e.Sha256))
                lines.Add($"SHA-256: {e.Sha256}");

            txtSpecs.Text = string.Join(Environment.NewLine, lines);
            btnInstall.IsEnabled = !string.IsNullOrWhiteSpace(e.DownloadUrl) || !string.IsNullOrWhiteSpace(e.InlineKnowledgeMarkdown);
            btnUninstall.IsEnabled = row.IsInstalled;
            btnVote.IsEnabled = true;
        }

        async Task RefreshFromGitHubAsync()
        {
            if (dialogClosed || dialogCts.IsCancellationRequested)
                return;

            btnRefresh.IsEnabled = false;
            lblStatus.Text = isEn ? "Fetching community catalog from GitHub..." : "Consultando catálogo comunitario en GitHub...";
            try
            {
                var (ok, catalog, err) = await hubClient.FetchCatalogAsync(dialogCts.Token);
                if (dialogClosed || dialogCts.IsCancellationRequested)
                    return;

                if (ok && catalog.Packs.Count > 0)
                {
                    loadedEntries = catalog.Packs;
                    foreach (var p in loadedEntries.Take(8))
                    {
                        if (dialogClosed || dialogCts.IsCancellationRequested)
                            return;
                        _ = await hubClient.EnrichVotesFromGitHubAsync(p, dialogCts.Token);
                    }
                    if (dialogClosed || dialogCts.IsCancellationRequested)
                        return;
                    lblStatus.Text = isEn
                        ? $"Loaded {loadedEntries.Count} community pack(s) from GitHub."
                        : $"Se cargaron {loadedEntries.Count} pack(s) comunitarios desde GitHub.";
                }
                else
                {
                    lblStatus.Text = isEn
                        ? $"Offline / fallback starter catalog active ({err})."
                        : $"Catálogo inicial local activo ({err}).";
                }
                RenderFilteredList();
                UpdateSelectedDetails();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!dialogClosed)
                    lblStatus.Text = isEn
                        ? $"Offline / fallback starter catalog active ({ex.Message})."
                        : $"Catálogo inicial local activo ({ex.Message}).";
            }
            finally
            {
                if (!dialogClosed)
                    btnRefresh.IsEnabled = true;
            }
        }

        cmbFilter.SelectionChanged += (_, _) => { RenderFilteredList(); UpdateSelectedDetails(); };
        lstPacks.SelectionChanged += (_, _) => UpdateSelectedDetails();
        btnRefresh.Click += async (_, _) => await RefreshFromGitHubAsync();

        btnInstall.Click += async (_, _) =>
        {
            if (dialogClosed || lstPacks.SelectedItem is not PackRowView row) return;
            btnInstall.IsEnabled = false;
            lblStatus.Text = isEn ? $"Verifying SHA-256 & installing '{row.Entry.Name}'..." : $"Verificando SHA-256 e instalando '{row.Entry.Name}'...";
            try
            {
                var (ok, msg, _) = await hubClient.DownloadAndInstallAsync(row.Entry, repo, dialogCts.Token);
                if (dialogClosed || dialogCts.IsCancellationRequested)
                    return;
                lblStatus.Text = msg;
                if (ok)
                {
                    onPacksChanged();
                    RenderFilteredList();
                    UpdateSelectedDetails();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            finally
            {
                if (!dialogClosed)
                    btnInstall.IsEnabled = true;
            }
        };

        btnUninstall.Click += (_, _) =>
        {
            if (lstPacks.SelectedItem is not PackRowView row) return;
            if (CommunityPackCodec.UninstallPack(row.Entry.GameId, row.Entry.PackId, repo))
            {
                lblStatus.Text = isEn ? $"Uninstalled '{row.Entry.Name}'." : $"Se desinstaló '{row.Entry.Name}'.";
                onPacksChanged();
                RenderFilteredList();
                UpdateSelectedDetails();
            }
        };

        btnVote.Click += (_, _) =>
        {
            if (lstPacks.SelectedItem is not PackRowView row) return;
            var url = hubClient.BuildVoteAndDiscussionUrl(row.Entry);
            if (!GitHubCommunityHubClient.IsAllowedGitHubDownloadUrl(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        };

        btnImportLocal.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog
            {
                Title = isEn ? "Import local .hudpack package" : "Importar paquete .hudpack local",
                Filter = "HUDMind Community Pack (*.hudpack)|*.hudpack"
            };
            if (dlg.ShowDialog(win) != true) return;
            var val = CommunityPackCodec.InspectAndValidateFile(dlg.FileName);
            var (ok, msg, _) = CommunityPackCodec.InstallValidatedPack(val, repo);
            lblStatus.Text = msg;
            if (ok)
            {
                onPacksChanged();
                RenderFilteredList();
                UpdateSelectedDetails();
            }
        };

        btnExportShare.Click += (_, _) =>
        {
            string selectedGame = (cmbFilter.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? (initialGameId ?? "universal");
            if (selectedGame == "all") selectedGame = initialGameId ?? "rocket_league";
            var prof = profiles.FirstOrDefault(p => string.Equals(p.Manifest.GameId, selectedGame, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault();
            if (prof is null) return;

            var saveDlg = new SaveFileDialog
            {
                Title = isEn ? "Export declarative .hudpack to share" : "Exportar .hudpack declarativo para compartir",
                Filter = "HUDMind Community Pack (*.hudpack)|*.hudpack",
                FileName = $"{prof.Manifest.GameId}-community-pack.hudpack"
            };
            if (saveDlg.ShowDialog(win) != true) return;

            var manifest = new CommunityPackManifest
            {
                PackId = $"{prof.Manifest.GameId}_custom_{DateTime.UtcNow:MMdd}",
                Name = $"{prof.Manifest.DisplayName} Community Pack",
                Version = "1.0.0",
                GameId = prof.Manifest.GameId,
                Author = Environment.UserName.Length > 24 ? Environment.UserName[..24] : Environment.UserName,
                PackKind = "playbook",
                Description = $"Community tactical playbook & rules for {prof.Manifest.DisplayName}.",
                TargetRankTier = "All Ranks",
                TargetResolution = "Any",
                HardwareRequirements = "0% GPU · CPU only",
                Tags = [prof.Manifest.GameId, "community"]
            };
            var contents = new CommunityPackContents(
                KnowledgeBaseMarkdown: string.IsNullOrWhiteSpace(prof.KnowledgeGuide) ? prof.TacticalSummary : prof.KnowledgeGuide,
                CustomRulesMarkdown: prof.CustomRules);

            var (ok, err, sha) = CommunityPackCodec.ExportPack(manifest, contents, saveDlg.FileName);
            if (!ok)
            {
                lblStatus.Text = err;
                return;
            }

            lblStatus.Text = isEn
                ? $"Exported .hudpack (SHA-256: {sha[..16]}...) — opening GitHub submission form..."
                : $"Pack .hudpack exportado (SHA-256: {sha[..16]}...) — abriendo formulario de publicación en GitHub...";
            try
            {
                var submitUrl = hubClient.BuildSubmitPackUrl(manifest, sha);
                if (GitHubCommunityHubClient.IsAllowedGitHubDownloadUrl(submitUrl))
                    Process.Start(new ProcessStartInfo(submitUrl) { UseShellExecute = true });
            }
            catch { }
        };

        if (!string.IsNullOrWhiteSpace(initialGameId) &&
            !string.Equals(initialGameId, "universal", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < cmbFilter.Items.Count; i++)
            {
                if (cmbFilter.Items[i] is ComboBoxItem ci &&
                    string.Equals(ci.Tag?.ToString(), initialGameId, StringComparison.OrdinalIgnoreCase))
                {
                    cmbFilter.SelectedIndex = i;
                    break;
                }
            }
        }

        RenderFilteredList();
        UpdateSelectedDetails();
        win.Loaded += async (_, _) => await RefreshFromGitHubAsync();
        win.ShowDialog();
    }

    private static List<CommunityHubEntry> BuildBundledFallbackEntries() =>
    [
        new CommunityHubEntry
        {
            PackId = "rl_champ_rotation_pack",
            Name = "RL Champ/GC 2v2 Rotation & Boost Discipline",
            GameId = "rocket_league",
            PackKind = "playbook",
            Version = "1.0.0",
            Author = "HUDMind Community",
            Description = "Structured 2v2 Champ/GC playbook focusing on backpost transitions, 1st/2nd man spacing, small-pad boost lanes, and low-risk last-man shadow defense.",
            TargetRankTier = "Diamond 3 – GC2",
            TargetResolution = "Any",
            HardwareRequirements = "0% GPU · CPU only",
            Language = "bilingual",
            Tags = ["2v2", "rotation", "boost", "advanced"],
            Verified = true,
            InlineKnowledgeMarkdown =
                "## Community Pack: 2v2 Champ/GC Discipline [tags: 2v2, rotation, boost, advanced, pro]\n" +
                "- **First-Man Recovery:** After any aerial or corner 50/50, land with powerslide and rotate away from the play along small pads so your teammate reads your exit immediately.\n" +
                "- **Second-Man Depth:** Stay within 1/3 field behind the play—close enough to punish midfield turnovers, deep enough never to get boomed over."
        },
        new CommunityHubEntry
        {
            PackId = "cs2_mirage_inferno_util",
            Name = "CS2 Mirage & Inferno Utility + MR12 Eco Pack",
            GameId = "cs2",
            PackKind = "playbook",
            Version = "1.0.0",
            Author = "HUDMind Community",
            Description = "Map-specific Mid/Banana utility protocols, CT anchor discipline, and MR12 loss-bonus buy synchronization.",
            TargetRankTier = "Premier 10k – Faceit 9",
            TargetResolution = "Any",
            HardwareRequirements = "0% GPU · CPU only",
            Language = "bilingual",
            Tags = ["mirage", "inferno", "buy_phase", "economy", "post_plant"],
            Verified = true,
            InlineKnowledgeMarkdown =
                "## Community Pack: Mirage & Inferno Utility [tags: mirage, inferno, combat, post_plant, buy_phase]\n" +
                "- **Mirage Mid Control:** Never cross Top Mid dry without Window smoke or Connector flash; CT Mid player must play anti-flash and trade from Short/Con.\n" +
                "- **Inferno Banana Protocol:** Contest early with 2 players + Molotov Car + HE timing; do not over-peek once control is secured."
        },
        new CommunityHubEntry
        {
            PackId = "aoe2_arabia_meta_pack",
            Name = "AoE2:DE Arabia Meta Timings & Transitions",
            GameId = "aoe2_de",
            PackKind = "build_orders",
            Version = "1.0.0",
            Author = "HUDMind Community",
            Description = "Dark-to-Castle Arabia macro transitions: Scouts into Knights, Archers into Crossbow power spike, and defensive Skirmisher pivots.",
            TargetRankTier = "900 – 1600 ELO",
            TargetResolution = "Any",
            HardwareRequirements = "0% GPU · CPU only",
            Language = "bilingual",
            Tags = ["arabia", "scouts", "archers", "feudal", "castle", "economy"],
            Verified = true,
            InlineKnowledgeMarkdown =
                "## Community Pack: Arabia Meta Transitions [tags: scouts, archers, feudal, castle, economy]\n" +
                "- **Crossbow Power Spike:** Mass 12+ Archers while aging to Castle Age, queue Bodkin Arrow + Crossbowman immediately upon hitting Castle.\n" +
                "- **Farm Transition:** Seed 14–16 farms in Feudal before banking 800 Food to avoid floating Wood without Castle Age uptime."
        }
    ];

    private static System.Windows.Controls.Button MakeButton(string text, string bgHex) =>
        new()
        {
            Content = text,
            Padding = new Thickness(11, 5, 11, 5),
            Background = FrozenBrush(bgHex),
            Foreground = FrozenBrush("#F8FAFC"),
            BorderBrush = FrozenBrush("#334155"),
            BorderThickness = new Thickness(1),
            FontWeight = FontWeights.SemiBold,
            FontSize = 11.5,
            Cursor = System.Windows.Input.Cursors.Hand
        };

    private static System.Windows.Media.Brush ThemeBrush(string resourceKey, string fallbackHex) =>
        System.Windows.Application.Current?.TryFindResource(resourceKey) as System.Windows.Media.Brush
        ?? FrozenBrush(fallbackHex);

    private static SolidColorBrush FrozenBrush(string hex)
    {
        var b = new SolidColorBrush((MediaColor)MediaColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
