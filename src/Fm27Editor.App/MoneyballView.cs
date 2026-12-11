using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    public sealed record MoneyballRoleOption(RoleDefinition? Role, string LabelKey, bool IsGeneral = false)
    {
        public override string ToString() => IsGeneral ? Loc.S(LabelKey) : LabelKey;
    }

    public sealed record MoneyballModeOption(SimilarityMode Mode, string LabelKey)
    {
        public override string ToString() => Loc.S(LabelKey);
    }

    public sealed record MoneyballRow(PlayerRecord Player, double SimilarityPercent, double StylePercent, long? WageDiff, DateOnly? GameDate)
    {
        public string MatchText => $"{SimilarityPercent:0.0}%";
        public string StyleText => $"{StylePercent:0.0}%";
        public string Name => Player.DisplayName;
        public int? ResolvedAge => GameDate is { } d ? Player.AgeOn(d) : Player.Age;
        public string AgeText => ResolvedAge?.ToString(CultureInfo.InvariantCulture) ?? "";
        public string Position => Player.PositionSummary;
        public string Club => string.IsNullOrEmpty(Player.ClubName) ? Loc.S("Free agent") : Player.ClubName;
        public string CaText => Player.CurrentAbility.ToString(CultureInfo.InvariantCulture);
        public string PaText => Player.PotentialAbility.ToString(CultureInfo.InvariantCulture);
        public string WageText => Player.Contract is { } c ? CurrencySetting.Format(c.Wage) : Loc.S("Free");
        public string WageDiffText => FormatWageDiff(WageDiff);
        public string ContractExpiresText => Player.Contract?.Expires is { } exp
            ? DateSetting.Format(exp)
            : Player.Contract is null ? Loc.S("Free agent") : "";

        public static string FormatWageDiff(long? wageDiff) => wageDiff switch
        {
            null => "—",
            > 0 => "+" + CurrencySetting.Format(wageDiff.Value),
            _ => CurrencySetting.Format(wageDiff.Value),
        };
    }

    Control? moneyballView;
    DataGrid? moneyballGrid;
    Button? moneyballTargetButton;
    ComboBox? moneyballRoleCombo;
    ComboBox? moneyballModeCombo;
    TextBox? moneyballMaxAgeBox;
    TextBox? moneyballMaxWageBox;
    TextBox? moneyballMinCaBox;
    TextBox? moneyballMinPaBox;
    TextBox? moneyballMinSimBox;
    CheckBox? moneyballExcludeClubBox;
    CheckBox? moneyballExpiringFreeBox;
    Button? moneyballSearchButton;
    Button? moneyballResetButton;
    Button? moneyballCompareButton;
    TextBlock? moneyballStatusLabel;
    TextBlock? moneyballMaxWageLabel;

    PlayerRecord? moneyballTarget;
    int? moneyballTargetId;
    string? moneyballTargetName;
    readonly LatestSearch moneyballLatestSearch = new();
    readonly object moneyballIndexGate = new();
    PlayerSimilarityIndex? moneyballIndex;
    IReadOnlyList<PlayerRecord>? moneyballIndexSource;
    bool moneyballSuppressEvents;
    bool moneyballDirty;

    public static IReadOnlyList<MoneyballModeOption> BuildMoneyballModeOptions() =>
    [
        new(SimilarityMode.DirectReplacement, "Direct Replacement"),
        new(SimilarityMode.PlaystyleClone, "Playstyle Clone"),
    ];

    public static IReadOnlyList<MoneyballRoleOption> BuildMoneyballRoleOptions(PlayerRecord? target)
    {
        var list = new List<MoneyballRoleOption>
        {
            new(null, "General (Position Profile)", IsGeneral: true),
        };
        var roles = target is not null
            ? PlayerSimilarityService.AvailableRolesFor(target)
            : RoleScores.All;
        foreach (var r in roles)
            list.Add(new(r, $"{r.Code} — {r.Name}"));
        return list;
    }

    IReadOnlyList<PlayerRecord> MoneyballPlayerPool()
    {
        if (backend.Data?.Players is { Count: > 0 } loaded) return loaded;
        return rows.OfType<PlayerRecord>().ToArray();
    }

    void OpenMoneyballTab(PlayerRecord? player)
    {
        if (busy || backend.SaveChanged) return;
        if (player is not null)
        {
            moneyballTarget = player;
            moneyballTargetId = player.Id;
            moneyballTargetName = player.FullName ?? player.DisplayName;
            moneyballDirty = true;
        }
        ShowListTab(3);
    }

    void OpenComparisonWith(PlayerRecord left, PlayerRecord right)
    {
        compareWith = right.Address;
        pendingSection = "Comparison";
        ShowDetailTab(left);
        if (pendingSection is not null) RenderEditor();
    }

    Control BuildMoneyballView()
    {
        moneyballTargetButton = new Button
        {
            MinWidth = 220,
            MaxWidth = 290,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = Loc.S("Choose target player"),
        };
        moneyballTargetButton.Click += async (_, _) => await PickMoneyballTargetAsync();

        moneyballRoleCombo = new ComboBox { MinWidth = 220, MaxWidth = 270 };
        moneyballRoleCombo.SelectionChanged += (_, _) =>
        {
            if (!moneyballSuppressEvents) RunMoneyballSearch();
        };

        moneyballModeCombo = new ComboBox
        {
            MinWidth = 175,
            MaxWidth = 210,
            ItemsSource = BuildMoneyballModeOptions(),
            SelectedIndex = 0,
        };
        moneyballModeCombo.SelectionChanged += (_, _) =>
        {
            if (!moneyballSuppressEvents) RunMoneyballSearch();
        };

        moneyballCompareButton = new Button { IsEnabled = false };
        Loc.BindContent(moneyballCompareButton, "Compare");
        Loc.BindTip(moneyballCompareButton, "Compare selected player with target player");
        moneyballCompareButton.Click += (_, _) => CompareSelectedMoneyballMatch();

        moneyballStatusLabel = new TextBlock
        {
            Foreground = UiKit.TextMuted,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var row1 = new DockPanel { LastChildFill = true };
        var row1Right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { moneyballCompareButton, moneyballStatusLabel },
        };
        DockPanel.SetDock(row1Right, Dock.Right);

        var row1Left = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 6,
            Children =
            {
                LabeledInline("Target Player", moneyballTargetButton),
                LabeledInline("Comparison Role", moneyballRoleCombo),
                LabeledInline("Mode", moneyballModeCombo),
            },
        };
        row1.Children.Add(row1Right);
        row1.Children.Add(row1Left);

        moneyballMaxAgeBox = SmallFilterBox(58, "24");
        moneyballMaxWageBox = SmallFilterBox(96, "50000");
        moneyballMinCaBox = SmallFilterBox(58, "120");
        moneyballMinPaBox = SmallFilterBox(58, "140");
        moneyballMinSimBox = SmallFilterBox(58, "75");

        moneyballExcludeClubBox = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        Loc.Bind(moneyballExcludeClubBox, () => moneyballExcludeClubBox.Content = Loc.S("Exclude same club"));
        moneyballExcludeClubBox.IsCheckedChanged += (_, _) => { if (!moneyballSuppressEvents) RunMoneyballSearch(); };

        moneyballExpiringFreeBox = new CheckBox { IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        Loc.Bind(moneyballExpiringFreeBox, () => moneyballExpiringFreeBox.Content = Loc.S("Expiring / Free"));
        Loc.BindTip(moneyballExpiringFreeBox, "Only free agents or contracts expiring within 12 months");
        moneyballExpiringFreeBox.IsCheckedChanged += (_, _) => { if (!moneyballSuppressEvents) RunMoneyballSearch(); };

        moneyballSearchButton = new Button { Classes = { "accent" }, Height = 26, Padding = new Thickness(12, 0) };
        Loc.BindContent(moneyballSearchButton, "Find Similar");
        moneyballSearchButton.Click += (_, _) => RunMoneyballSearch();

        moneyballResetButton = new Button { Height = 26, Padding = new Thickness(10, 0) };
        Loc.BindContent(moneyballResetButton, "Reset Filters");
        moneyballResetButton.Click += (_, _) => ResetMoneyballFilters();

        moneyballMaxWageLabel = new TextBlock
        {
            Foreground = UiKit.TextSecondary,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Loc.Bind(moneyballMaxWageLabel, () => UpdateMoneyballWageLabel());

        var row2 = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10,
            LineSpacing = 6,
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                LabeledInline("Max Age", moneyballMaxAgeBox),
                WrapControl(moneyballMaxWageLabel, moneyballMaxWageBox),
                LabeledInline("Min CA", moneyballMinCaBox),
                LabeledInline("Min PA", moneyballMinPaBox),
                LabeledInlineWithTip("Min %", "Minimum similarity (0–100%)", moneyballMinSimBox),
                moneyballExcludeClubBox,
                moneyballExpiringFreeBox,
                moneyballSearchButton,
                moneyballResetButton,
            },
        };

        foreach (var box in new[] { moneyballMaxAgeBox, moneyballMaxWageBox, moneyballMinCaBox, moneyballMinPaBox, moneyballMinSimBox })
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    RunMoneyballSearch();
                    e.Handled = true;
                }
            };
        }

        var filterBar = new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 8),
            Child = new StackPanel { Children = { row1, row2 } },
        };

        moneyballGrid = ToolGrid.Create();
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("Match %", r => r.MatchText, 82, "Hybrid similarity score for selected mode (0–100%)"));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("Style %", r => r.StyleText, 78, "Playstyle similarity (Global-Centered Weighted Cosine, 0–100%)"));
        moneyballGrid.Columns.Add(ToolGrid.StarText<MoneyballRow>("Name", r => r.Name, 1.35, 150, "Player name", bold: true));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("Age", r => r.AgeText, 52, "Age"));
        moneyballGrid.Columns.Add(ToolGrid.Text<MoneyballRow>("Pos", r => r.Position, 118, "Positions rated 15 or more"));
        moneyballGrid.Columns.Add(ToolGrid.StarText<MoneyballRow>("Club", r => r.Club, 1.1, 130, "Current club"));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("CA", r => r.CaText, 54, "Current Ability"));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("PA", r => r.PaText, 54, "Potential Ability"));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("Wage", r => r.WageText, 115, "Weekly wage"));
        moneyballGrid.Columns.Add(ToolGrid.Number<MoneyballRow>("Wage Diff", r => r.WageDiffText, 125, "Weekly wage difference compared to target player"));
        moneyballGrid.Columns.Add(ToolGrid.Text<MoneyballRow>("Contract Expires", r => r.ContractExpiresText, 108, "Contract expiry date"));

        ToolGrid.EnableSort(moneyballGrid, new Dictionary<string, Func<MoneyballRow, IComparable?>>
        {
            ["Match %"] = r => r.SimilarityPercent,
            ["Style %"] = r => r.StylePercent,
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Age"] = r => r.ResolvedAge,
            ["Pos"] = r => r.Position.ToLowerInvariant(),
            ["Club"] = r => r.Club.ToLowerInvariant(),
            ["CA"] = r => r.Player.CurrentAbility,
            ["PA"] = r => r.Player.PotentialAbility,
            ["Wage"] = r => r.Player.Contract?.Wage ?? -1,
            ["Wage Diff"] = r => r.WageDiff,
            ["Contract Expires"] = r => r.Player.Contract?.Expires,
        });

        moneyballGrid.SelectionChanged += (_, _) => UpdateMoneyballCompareState();
        moneyballGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && moneyballGrid.SelectedItem is MoneyballRow row)
                ShowDetailTab(row.Player);
        };
        moneyballGrid.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && moneyballGrid.SelectedItem is MoneyballRow row)
            {
                ShowDetailTab(row.Player);
                e.Handled = true;
            }
        };
        AttachPlayerContextMenu(moneyballGrid, item => (item as MoneyballRow)?.Player, RunMoneyballSearch);

        var dock = new DockPanel { Background = UiKit.WindowBg };
        DockPanel.SetDock(filterBar, Dock.Top);
        dock.Children.Add(filterBar);
        dock.Children.Add(moneyballGrid);

        SyncMoneyballTargetControls(selectDefaultRole: true);
        return dock;

        static TextBox SmallFilterBox(double width, string watermark) => new()
        {
            Width = width,
            MinHeight = 26,
            Height = 26,
            Watermark = watermark,
            VerticalAlignment = VerticalAlignment.Center,
        };

        static StackPanel WrapControl(Control label, Control control) => new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { label, control },
        };

        static StackPanel LabeledInline(string key, Control control)
        {
            var tb = new TextBlock
            {
                Foreground = UiKit.TextSecondary,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Loc.BindText(tb, key);
            return WrapControl(tb, control);
        }

        static StackPanel LabeledInlineWithTip(string key, string tipKey, Control control)
        {
            var tb = new TextBlock
            {
                Foreground = UiKit.TextSecondary,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Loc.BindText(tb, key);
            Loc.BindTip(tb, tipKey);
            return WrapControl(tb, control);
        }
    }

    void UpdateMoneyballWageLabel()
    {
        if (moneyballMaxWageLabel is null) return;
        moneyballMaxWageLabel.Text = Loc.F("Max Wage ({0})", CurrencySetting.Current.Symbol);
    }

    void UpdateMoneyballCompareState()
    {
        if (moneyballCompareButton is null || moneyballGrid is null) return;
        moneyballCompareButton.IsEnabled = moneyballTarget is not null
            && moneyballGrid.SelectedItem is MoneyballRow row
            && row.Player.Address != moneyballTarget.Address;
    }

    void CompareSelectedMoneyballMatch()
    {
        if (moneyballTarget is null || moneyballGrid?.SelectedItem is not MoneyballRow row) return;
        if (row.Player.Address == moneyballTarget.Address) return;
        OpenComparisonWith(moneyballTarget, row.Player);
    }

    async Task PickMoneyballTargetAsync()
    {
        var pool = MoneyballPlayerPool();
        if (pool.Count == 0) return;

        var choices = pool
            .Where(p => p.Gender != Gender.Women && p.Club?.Gender != Gender.Women)
            .OrderByDescending(p => p.CurrentAbility)
            .Select(p =>
            {
                string club = string.IsNullOrEmpty(p.ClubName) ? Loc.S("Free agent") : p.ClubName;
                string label = $"{p.DisplayName} ({club}) · CA {p.CurrentAbility}";
                return (label, target: new RelationTarget(label, p.Address));
            })
            .ToList();

        var chosen = await PickerDialog.Show<RelationTarget>(
            this,
            Loc.S("Choose target player"),
            q => choices.Where(c => PickerSearch.Hit(q, c.label)).ToList());

        if (chosen is null) return;
        var picked = pool.FirstOrDefault(p => p.Address == chosen.Address);
        if (picked is null) return;

        moneyballTarget = picked;
        moneyballTargetId = picked.Id;
        moneyballTargetName = picked.FullName ?? picked.DisplayName;
        SyncMoneyballTargetControls(selectDefaultRole: true);
        RunMoneyballSearch();
    }

    void SyncMoneyballTargetControls(bool selectDefaultRole)
    {
        moneyballSuppressEvents = true;
        try
        {
            if (moneyballTargetButton is not null)
            {
                if (moneyballTarget is { } t)
                {
                    string club = string.IsNullOrEmpty(t.ClubName) ? Loc.S("Free agent") : t.ClubName;
                    moneyballTargetButton.Content = $"{t.DisplayName} ({club})";
                }
                else
                {
                    moneyballTargetButton.Content = Loc.S("Choose target player");
                }
            }

            UpdateMoneyballWageLabel();

            if (moneyballRoleCombo is not null)
            {
                var previousRoleCode = (moneyballRoleCombo.SelectedItem as MoneyballRoleOption)?.Role?.Code;
                var options = BuildMoneyballRoleOptions(moneyballTarget);
                moneyballRoleCombo.ItemsSource = options;

                if (selectDefaultRole && moneyballTarget is not null)
                {
                    var best = PlayerSimilarityService.BestDefaultRole(moneyballTarget);
                    int idx = -1;
                    for (int i = 0; i < options.Count; i++)
                    {
                        if (string.Equals(options[i].Role?.Code, best.Code, StringComparison.Ordinal))
                        {
                            idx = i;
                            break;
                        }
                    }
                    moneyballRoleCombo.SelectedIndex = idx >= 0 ? idx : 0;
                }
                else if (previousRoleCode is not null)
                {
                    int idx = -1;
                    for (int i = 0; i < options.Count; i++)
                    {
                        if (string.Equals(options[i].Role?.Code, previousRoleCode, StringComparison.Ordinal))
                        {
                            idx = i;
                            break;
                        }
                    }
                    moneyballRoleCombo.SelectedIndex = idx >= 0 ? idx : 0;
                }
                else
                {
                    moneyballRoleCombo.SelectedIndex = 0;
                }
            }
        }
        finally
        {
            moneyballSuppressEvents = false;
        }
        UpdateMoneyballCompareState();
    }

    void ResetMoneyballFilters()
    {
        moneyballSuppressEvents = true;
        try
        {
            if (moneyballMaxAgeBox is not null) moneyballMaxAgeBox.Text = "";
            if (moneyballMaxWageBox is not null) moneyballMaxWageBox.Text = "";
            if (moneyballMinCaBox is not null) moneyballMinCaBox.Text = "";
            if (moneyballMinPaBox is not null) moneyballMinPaBox.Text = "";
            if (moneyballMinSimBox is not null) moneyballMinSimBox.Text = "";
            if (moneyballExcludeClubBox is not null) moneyballExcludeClubBox.IsChecked = true;
            if (moneyballExpiringFreeBox is not null) moneyballExpiringFreeBox.IsChecked = false;
        }
        finally
        {
            moneyballSuppressEvents = false;
        }
        RunMoneyballSearch();
    }

    void InvalidateMoneyball()
    {
        moneyballLatestSearch.Cancel();
        moneyballDirty = true;
        moneyballTarget = null;
        lock (moneyballIndexGate)
        {
            moneyballIndex = null;
            moneyballIndexSource = null;
        }
        if (moneyballGrid is not null) ToolGrid.SetItems(moneyballGrid, Array.Empty<MoneyballRow>());
        UpdateMoneyballCompareState();
    }

    void RefreshMoneyballView()
    {
        var pool = MoneyballPlayerPool();
        if (moneyballTarget is null && pool.Count > 0)
        {
            moneyballTarget = moneyballTargetId is { } tid
                ? pool.FirstOrDefault(p => p.Id == tid)
                : (!string.IsNullOrEmpty(moneyballTargetName)
                    ? pool.FirstOrDefault(p => string.Equals(p.FullName ?? p.DisplayName, moneyballTargetName, StringComparison.OrdinalIgnoreCase))
                    : null);
        }
        else if (moneyballTarget is not null && pool.Count > 0 && pool.All(p => p.Address != moneyballTarget.Address))
        {
            moneyballTarget = moneyballTargetId is { } tid ? pool.FirstOrDefault(p => p.Id == tid) : null;
        }

        SyncMoneyballTargetControls(selectDefaultRole: moneyballDirty);
        moneyballDirty = false;
        RunMoneyballSearch();
    }

    async void RunMoneyballSearch()
    {
        if (moneyballGrid is null) return;
        var pool = MoneyballPlayerPool();
        if (moneyballTarget is not { } target || pool.Count == 0 || backend.State.Status != ConnectionStatus.Connected)
        {
            ToolGrid.SetItems(moneyballGrid, Array.Empty<MoneyballRow>());
            if (moneyballStatusLabel is not null)
                moneyballStatusLabel.Text = Loc.S("Load Game and select a target player to find similar players.");
            UpdateMoneyballCompareState();
            return;
        }

        RoleDefinition? role = (moneyballRoleCombo?.SelectedItem as MoneyballRoleOption)?.Role;
        SimilarityMode mode = (moneyballModeCombo?.SelectedItem as MoneyballModeOption)?.Mode ?? SimilarityMode.DirectReplacement;
        int? maxAge = ParseOptionalInt(moneyballMaxAgeBox?.Text);
        long? maxWageDisplay = ParseOptionalLong(moneyballMaxWageBox?.Text);
        long? maxWagePounds = maxWageDisplay is { } disp ? CurrencySetting.FromDisplay(disp) : null;
        short? minCa = ParseOptionalShort(moneyballMinCaBox?.Text);
        short? minPa = ParseOptionalShort(moneyballMinPaBox?.Text);
        double minSim = ParseOptionalDouble(moneyballMinSimBox?.Text) is { } ms ? Math.Clamp(ms, 0.0, 100.0) : 0.0;
        bool excludeSameClub = moneyballExcludeClubBox?.IsChecked == true;
        bool expiringOrFree = moneyballExpiringFreeBox?.IsChecked == true;
        DateOnly? gameDate = backend.GameDate;

        var query = new SimilarityQuery
        {
            Target = target,
            Role = role,
            Mode = mode,
            MaxAge = maxAge,
            MaxWage = maxWagePounds,
            MinCa = minCa,
            MinPa = minPa,
            MinSimilarity = minSim,
            ExcludeSameClub = excludeSameClub,
            ExpiringOrFreeOnly = expiringOrFree,
            GameDate = gameDate,
            MaxResults = 50,
        };

        var result = await moneyballLatestSearch.RunAsync(ct =>
        {
            PlayerSimilarityIndex index;
            lock (moneyballIndexGate)
            {
                if (moneyballIndex is null || !ReferenceEquals(moneyballIndexSource, pool))
                {
                    moneyballIndex = PlayerSimilarityIndex.Build(pool);
                    moneyballIndexSource = pool;
                }
                index = moneyballIndex;
            }

            var sw = Stopwatch.StartNew();
            var matches = PlayerSimilarityService.FindSimilar(index, query, ct);
            sw.Stop();
            var rowsOut = new MoneyballRow[matches.Count];
            for (int i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                rowsOut[i] = new MoneyballRow(m.Player, m.SimilarityPercent, m.StylePercent, m.WageDiff, gameDate);
            }
            return new MoneyballSearchResult(rowsOut, sw.Elapsed.TotalMilliseconds, pool.Count);
        }, TimeSpan.Zero);

        if (result is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            ToolGrid.SetItems(moneyballGrid, result.Rows);
            if (moneyballStatusLabel is not null)
                moneyballStatusLabel.Text = Loc.F("Top {0:N0} matches · scanned {1:N0} players in {2:0.0} ms", result.Rows.Length, result.Scanned, result.ElapsedMs);
            UpdateMoneyballCompareState();
        });
    }

    sealed record MoneyballSearchResult(MoneyballRow[] Rows, double ElapsedMs, int Scanned);

    static int? ParseOptionalInt(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    static short? ParseOptionalShort(string? text) =>
        short.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out short v) ? v : null;

    static long? ParseOptionalLong(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string clean = text.Trim().Replace(",", "").Replace(".", "");
        return long.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? Math.Max(0, v) : null;
    }

    static double? ParseOptionalDouble(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }
}
