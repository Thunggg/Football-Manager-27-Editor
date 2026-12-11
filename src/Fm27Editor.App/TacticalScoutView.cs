using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    public sealed record TacticalEnumOption<T>(T Value, string LabelKey) where T : struct, Enum
    {
        public override string ToString() => Loc.S(LabelKey);
    }

    public sealed record TacticalRoleOption(PhaseRole Role, string LabelKey)
    {
        public override string ToString() => Loc.S(LabelKey);
    }

    public sealed record TacticalPresetOption(string Key)
    {
        public override string ToString() => Loc.S(Key);
    }

    public sealed record TacticalBestXiRow(
        int SlotNumber,
        int SlotIndex,
        string PhasePositions,
        string RolesText,
        PlayerRecord? Player,
        float? TotalFit,
        float? IpFit,
        float? OopFit)
    {
        public string SlotText => $"#{SlotNumber}";
        public string PlayerName => Player?.DisplayName ?? "—";
        public string TotalText => TotalFit is { } v ? $"{v:0.0}%" : "—";
        public string IpText => IpFit is { } v ? $"{v:0.0}%" : "—";
        public string OopText => OopFit is { } v ? $"{v:0.0}%" : "—";
        public string CaPaText => Player is { } p ? $"{p.CurrentAbility}/{p.PotentialAbility}" : "—";
    }

    public sealed record TacticalCandidateRow(TacticalFitResult Fit, DateOnly? GameDate)
    {
        public PlayerRecord Player => Fit.Player;
        public string TotalText => $"{Fit.TotalFit:0.0}%";
        public string IpText => $"{Fit.IpFit:0.0}%";
        public string OopText => $"{Fit.OopFit:0.0}%";
        public string TraitRiskBadge => FormatBadge(Fit);
        public string TraitRiskTooltip => FormatTooltip(Fit);
        public string TacFamText => Fit.TacticalFamiliarityPct is { } v ? $"{v:0.0}%" : "—";
        public string Name => Player.DisplayName;
        public int? ResolvedAge => GameDate is { } d ? Player.AgeOn(d) : Player.Age;
        public string AgeText => ResolvedAge?.ToString(CultureInfo.InvariantCulture) ?? "";
        public string Club => string.IsNullOrEmpty(Player.ClubName) ? Loc.S("Free agent") : Player.ClubName;
        public string Position => Player.PositionSummary;
        public string CaPaText => $"{Player.CurrentAbility}/{Player.PotentialAbility}";
        public string WageText => Player.Contract is { } c ? CurrencySetting.Format(c.Wage) : Loc.S("Free");
        public string ContractExpiresText => Player.Contract?.Expires is { } exp
            ? DateSetting.Format(exp)
            : Player.Contract is null ? Loc.S("Free agent") : "";

        static string FormatBadge(TacticalFitResult fit)
        {
            float net = fit.TraitDelta + fit.HiddenDelta;
            int goodCount = System.Numerics.BitOperations.PopCount(fit.MatchedGoodTraits);
            int badCount = System.Numerics.BitOperations.PopCount(fit.MatchedBadTraits);
            string sign = net >= 0 ? "+" : "";
            return goodCount == 0 && badCount == 0
                ? $"{sign}{net:0.0}"
                : $"{sign}{net:0.0} ({goodCount}+/{badCount}-)";
        }

        static string FormatTooltip(TacticalFitResult fit)
        {
            var sb = new StringBuilder();
            if (fit.MatchedGoodTraits != 0)
            {
                sb.Append(Loc.S("Matched Traits")).Append(": ");
                AppendTraits(sb, fit.MatchedGoodTraits);
                sb.AppendLine();
            }
            if (fit.MatchedBadTraits != 0)
            {
                sb.Append(Loc.S("Conflicting Traits")).Append(": ");
                AppendTraits(sb, fit.MatchedBadTraits);
                sb.AppendLine();
            }
            sb.Append(Loc.S("Hidden / Personality Adjustment"))
                .Append(": ")
                .Append(fit.HiddenDelta >= 0 ? "+" : "")
                .Append(fit.HiddenDelta.ToString("0.0", Loc.FormatCulture))
                .Append('%');
            return sb.ToString().TrimEnd();
        }

        static void AppendTraits(StringBuilder sb, ulong mask)
        {
            bool first = true;
            for (int bit = 0; bit < PreferredMovesLabels.Names.Length; bit++)
            {
                if ((mask & (1UL << bit)) == 0) continue;
                if (!first) sb.Append(", ");
                sb.Append(PreferredMovesLabels.Display(bit));
                first = false;
            }
        }
    }

    Control? tacticalScoutView;
    TacticalFormationConfig tacticalConfig = TacticalFormationPresets.Create433To325();
    PossessionPhase tacticalPitchPhase = PossessionPhase.InPossession;
    int tacticalSelectedSlotIndex;
    bool tacticalSwapMode;
    bool tacticalSuppressEvents;
    BestXiResult? tacticalBestXi;
    ulong? tacticalMyClubAddress;
    ulong? tacticalHumanTeamAddress;
    PhaseRoleRatings? tacticalRoleCatalog;
    readonly LatestSearch tacticalLatestSearch = new();
    readonly LatestSearch tacticalBestXiLatestSearch = new();

    ComboBox? tacticalPresetCombo;
    Button? tacticalImportActiveBtn;
    Button? tacticalBestXiBtn;
    Button? tacticalPitchIpBtn;
    Button? tacticalPitchOopBtn;
    Button? tacticalSwapBtn;
    readonly Button?[] tacticalCellButtons = new Button?[24];

    TextBlock? tacticalSlotTitle;
    ComboBox? tacticalIpRoleCombo;
    ComboBox? tacticalOopRoleCombo;
    readonly Dictionary<IpPlayerInstruction, CheckBox> tacticalIpPiBoxes = [];
    readonly Dictionary<OopPlayerInstruction, CheckBox> tacticalOopPiBoxes = [];

    ComboBox? tacticalPassDirectCombo;
    ComboBox? tacticalTempoCombo;
    ComboBox? tacticalCreativeCombo;
    CheckBox? tacticalPlayOutBox;
    ComboBox? tacticalGkDistCombo;
    ComboBox? tacticalPosWonCombo;
    ComboBox? tacticalFocusPlayCombo;
    ComboBox? tacticalWidthCombo;
    CheckBox? tacticalPassSpaceBox;
    CheckBox? tacticalDribbleMoreBox;
    ComboBox? tacticalFlankSupportCombo;
    ComboBox? tacticalCrossingCombo;
    CheckBox? tacticalWorkBox;

    ComboBox? tacticalEngagementCombo;
    ComboBox? tacticalPosLostCombo;
    CheckBox? tacticalPreventGkBox;
    ComboBox? tacticalDefLineCombo;
    ComboBox? tacticalTriggerPressCombo;
    ComboBox? tacticalLineStepCombo;
    ComboBox? tacticalTrapCombo;
    ComboBox? tacticalTacklingCombo;

    Slider? tacticalIpWeightSlider;
    TextBlock? tacticalIpWeightLabel;

    ComboBox? tacticalSourceCombo;
    TextBox? tacticalMaxAgeBox;
    TextBox? tacticalMinCaBox;
    TextBox? tacticalMinPaBox;
    TextBox? tacticalMaxWageBox;
    TextBlock? tacticalMaxWageLabel;
    CheckBox? tacticalRetrainBox;
    CheckBox? tacticalTraitsBox;
    CheckBox? tacticalHiddenBox;
    TextBlock? tacticalStatusLabel;

    Border? tacticalBestXiCard;
    TextBlock? tacticalBestXiSummary;
    DataGrid? tacticalBestXiGrid;
    DataGrid? tacticalCandidatesGrid;

    PhaseRoleRatings GetTacticalCatalog() => tacticalRoleCatalog ??= LoadBundledRoleCatalog() ?? PhaseRoleRatings.Bundled;

    void OpenTacticalScoutTab()
    {
        if (busy || backend.SaveChanged) return;
        ShowListTab(4);
    }

    void InvalidateTacticalScout()
    {
        tacticalLatestSearch.Cancel();
        tacticalBestXiLatestSearch.Cancel();
        tacticalBestXi = null;
        tacticalMyClubAddress = null;
        tacticalHumanTeamAddress = null;
        if (tacticalBestXiCard is not null) tacticalBestXiCard.IsVisible = false;
        if (tacticalBestXiGrid is not null) ToolGrid.SetItems(tacticalBestXiGrid, Array.Empty<TacticalBestXiRow>());
        if (tacticalCandidatesGrid is not null) ToolGrid.SetItems(tacticalCandidatesGrid, Array.Empty<TacticalCandidateRow>());
        UpdateTacticalImportButtonState();
    }

    void RefreshTacticalScoutView()
    {
        ResolveHumanTeamAndClub();
        UpdateTacticalImportButtonState();
        RenderTacticalPitch();
        SyncTacticalSlotPanel();
        SyncTacticalTeamInstructions();
        RunTacticalSlotSearch();
    }

    void RefreshTacticalScoutLocalization()
    {
        if (tacticalScoutView is null) return;
        tacticalSuppressEvents = true;
        try
        {
            RefreshComboDisplay(tacticalPresetCombo);
            RefreshComboDisplay(tacticalIpRoleCombo);
            RefreshComboDisplay(tacticalOopRoleCombo);
            RefreshComboDisplay(tacticalPassDirectCombo);
            RefreshComboDisplay(tacticalTempoCombo);
            RefreshComboDisplay(tacticalCreativeCombo);
            RefreshComboDisplay(tacticalGkDistCombo);
            RefreshComboDisplay(tacticalPosWonCombo);
            RefreshComboDisplay(tacticalFocusPlayCombo);
            RefreshComboDisplay(tacticalWidthCombo);
            RefreshComboDisplay(tacticalFlankSupportCombo);
            RefreshComboDisplay(tacticalCrossingCombo);
            RefreshComboDisplay(tacticalEngagementCombo);
            RefreshComboDisplay(tacticalPosLostCombo);
            RefreshComboDisplay(tacticalDefLineCombo);
            RefreshComboDisplay(tacticalTriggerPressCombo);
            RefreshComboDisplay(tacticalLineStepCombo);
            RefreshComboDisplay(tacticalTrapCombo);
            RefreshComboDisplay(tacticalTacklingCombo);
            RefreshComboDisplay(tacticalSourceCombo);
            UpdateTacticalWageLabel();
            UpdateTacticalWeightLabel();
            SyncTacticalSlotHeaderText();
            RenderTacticalPitch();
            if (tacticalBestXiGrid is not null && tacticalBestXi is not null)
                BindBestXiGrid(tacticalBestXi);
        }
        finally
        {
            tacticalSuppressEvents = false;
        }
        RunTacticalSlotSearch();

        static void RefreshComboDisplay(ComboBox? cb)
        {
            if (cb is null) return;
            var items = cb.ItemsSource;
            int idx = cb.SelectedIndex;
            cb.ItemsSource = null;
            cb.ItemsSource = items;
            cb.SelectedIndex = idx;
        }
    }

    Control BuildTacticalScoutView()
    {
        tacticalConfig ??= TacticalFormationPresets.Create433To325();

        // --- Left Column: Top Action Bar ---
        var presetLabel = Loc.BindText(new TextBlock
        {
            FontSize = 12,
            Foreground = UiKit.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
        }, "Preset");

        tacticalPresetCombo = new ComboBox
        {
            MinWidth = 175,
            MaxWidth = 215,
            ItemsSource = TacticalFormationPresets.Names.Select(n => new TacticalPresetOption(n)).ToArray(),
            SelectedIndex = 0,
        };
        tacticalPresetCombo.SelectionChanged += (_, _) =>
        {
            if (tacticalSuppressEvents || tacticalPresetCombo.SelectedItem is not TacticalPresetOption opt) return;
            ApplyFormationConfig(TacticalFormationPresets.Create(opt.Key));
        };

        var saveJsonBtn = Loc.BindContent(new Button { Height = 26, Padding = new Thickness(9, 0) }, "Save JSON");
        saveJsonBtn.Click += async (_, _) => await SaveTacticalJsonAsync();

        var loadJsonBtn = Loc.BindContent(new Button { Height = 26, Padding = new Thickness(9, 0) }, "Load JSON");
        loadJsonBtn.Click += async (_, _) => await LoadTacticalJsonAsync();

        tacticalImportActiveBtn = Loc.BindContent(new Button { Height = 26, Padding = new Thickness(9, 0) }, "Import Active Tactic TI");
        Loc.BindTip(tacticalImportActiveBtn, "Read In-Possession and Out-of-Possession Team Instructions from the active human team's tactic in RAM");
        tacticalImportActiveBtn.Click += (_, _) => ImportActiveTacticTi();

        tacticalBestXiBtn = Loc.BindContent(new Button
        {
            Classes = { "accent" },
            Height = 26,
            Padding = new Thickness(11, 0),
        }, "Auto Pick Best XI");
        Loc.BindTip(tacticalBestXiBtn, "Find the globally optimal 11-player lineup using the Hungarian algorithm (no duplicate players)");
        tacticalBestXiBtn.Click += (_, _) => RunBestXiSearch();

        var leftToolbar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 6,
            LineSpacing = 5,
            Children = { presetLabel, tacticalPresetCombo, saveJsonBtn, loadJsonBtn, tacticalImportActiveBtn, tacticalBestXiBtn },
        };

        // --- Left Column: 2D 24-cell Pitch ---
        tacticalPitchIpBtn = Loc.BindContent(new Button { Height = 25, MinHeight = 25, Padding = new Thickness(10, 0), FontSize = 12 }, "In Possession (IP)");
        tacticalPitchIpBtn.Click += (_, _) =>
        {
            tacticalPitchPhase = PossessionPhase.InPossession;
            tacticalSwapMode = false;
            RenderTacticalPitch();
        };

        tacticalPitchOopBtn = Loc.BindContent(new Button { Height = 25, MinHeight = 25, Padding = new Thickness(10, 0), FontSize = 12 }, "Out of Possession (OOP)");
        tacticalPitchOopBtn.Click += (_, _) =>
        {
            tacticalPitchPhase = PossessionPhase.OutOfPossession;
            tacticalSwapMode = false;
            RenderTacticalPitch();
        };

        var syncOopBtn = Loc.BindContent(new Button { Height = 25, MinHeight = 25, Padding = new Thickness(8, 0), FontSize = 12 }, "Sync OOP to IP");
        Loc.BindTip(syncOopBtn, "Copy IP positions to OOP and resolve matching OOP roles");
        syncOopBtn.Click += (_, _) =>
        {
            tacticalConfig.SyncOopFromIp(GetTacticalCatalog());
            tacticalBestXi = null;
            if (tacticalBestXiCard is not null) tacticalBestXiCard.IsVisible = false;
            RenderTacticalPitch();
            SyncTacticalSlotPanel();
            RunTacticalSlotSearch();
        };

        tacticalSwapBtn = Loc.BindContent(new Button { Height = 25, MinHeight = 25, Padding = new Thickness(8, 0), FontSize = 12 }, "Swap Slot");
        Loc.BindTip(tacticalSwapBtn, "Click another outfield slot to swap positions with the selected slot");
        tacticalSwapBtn.Click += (_, _) =>
        {
            tacticalSwapMode = !tacticalSwapMode;
            RenderTacticalPitch();
        };

        var pitchTopBar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 5,
            LineSpacing = 4,
            Margin = new Thickness(8, 8, 8, 6),
            Children = { tacticalPitchIpBtn, tacticalPitchOopBtn, syncOopBtn, tacticalSwapBtn },
        };

        var pitchGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 5,
            RowSpacing = 5,
            Margin = new Thickness(8),
        };

        for (int i = 0; i < PitchGrid.Cells.Count; i++)
        {
            var cell = PitchGrid.Cells[i];
            var btn = new Button
            {
                Height = 42,
                MinHeight = 42,
                Padding = new Thickness(3, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
            };
            var captured = cell.Id;
            btn.Click += (_, _) => OnPitchCellClicked(captured);
            tacticalCellButtons[(int)cell.Id] = btn;
            Grid.SetRow(btn, cell.Row);
            Grid.SetColumn(btn, cell.Col);
            pitchGrid.Children.Add(btn);
        }

        var pitchSurfaceBorder = new Border
        {
            Background = UiKit.Brush("#0E1B18"),
            BorderBrush = UiKit.Brush("#1A4339"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(8, 0, 8, 8),
            Child = pitchGrid,
        };

        var pitchCard = UiKit.Card("Tactical Pitch (24 Cells)", new StackPanel { Children = { pitchTopBar, pitchSurfaceBorder } });

        // --- Left Column: Slot Role & PI Config ---
        tacticalSlotTitle = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeight.Bold,
            Foreground = UiKit.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
        };

        tacticalIpRoleCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        tacticalIpRoleCombo.SelectionChanged += (_, _) =>
        {
            if (tacticalSuppressEvents || tacticalIpRoleCombo.SelectedItem is not TacticalRoleOption opt) return;
            tacticalConfig.Slots[tacticalSelectedSlotIndex].IpRoleCode = opt.Role.Id;
            RenderTacticalPitch();
            RunTacticalSlotSearch();
        };

        tacticalOopRoleCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        tacticalOopRoleCombo.SelectionChanged += (_, _) =>
        {
            if (tacticalSuppressEvents || tacticalOopRoleCombo.SelectedItem is not TacticalRoleOption opt) return;
            tacticalConfig.Slots[tacticalSelectedSlotIndex].OopRoleCode = opt.Role.Id;
            RenderTacticalPitch();
            RunTacticalSlotSearch();
        };

        var rolesRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        rolesRow.Children.Add(LabeledStack("IP Role", tacticalIpRoleCombo));
        var oopRolePanel = LabeledStack("OOP Role", tacticalOopRoleCombo);
        Grid.SetColumn(oopRolePanel, 1);
        rolesRow.Children.Add(oopRolePanel);

        var piContent = BuildPlayerInstructionsEditor();
        var piExpander = new Expander
        {
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = piContent,
        };
        Loc.Bind(piExpander, () => piExpander.Header = Loc.S("Player Instructions (IP & OOP)"));

        var slotCardBody = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(10, 8),
            Children = { rolesRow, piExpander },
        };
        var slotCard = UiKit.Card("Slot", slotCardBody, customTitle: tacticalSlotTitle);

        // --- Left Column: Team Instructions (2 Tabs) + IP/OOP Weight ---
        var tiCard = BuildTeamInstructionsCard();

        var leftStack = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 0, 6, 8),
            Children = { leftToolbar, pitchCard, slotCard, tiCard },
        };

        var leftScroll = new ScrollViewer
        {
            Content = leftStack,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        // --- Right Column: Market Filters + Best XI + Top 50 ---
        var rightColumn = BuildRightScoutColumn();

        var mainSplit = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("455,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(10, 8),
            Background = UiKit.WindowBg,
        };
        Grid.SetColumn(leftScroll, 0);
        Grid.SetColumn(rightColumn, 1);
        mainSplit.Children.Add(leftScroll);
        mainSplit.Children.Add(rightColumn);

        tacticalSuppressEvents = true;
        try
        {
            RenderTacticalPitch();
            SyncTacticalSlotPanel();
            SyncTacticalTeamInstructions();
            UpdateTacticalImportButtonState();
            UpdateTacticalWageLabel();
            UpdateTacticalWeightLabel();
        }
        finally
        {
            tacticalSuppressEvents = false;
        }

        return mainSplit;
    }

    Control BuildPlayerInstructionsEditor()
    {
        tacticalIpPiBoxes.Clear();
        tacticalOopPiBoxes.Clear();

        static (IpPlayerInstruction Flag, string Label)[] IpPiItems() =>
        [
            (IpPlayerInstruction.TakeMoreRisks, "Take More Risks"),
            (IpPlayerInstruction.ShorterPassing, "Shorter Passing"),
            (IpPlayerInstruction.MoreDirectPasses, "More Direct Passes"),
            (IpPlayerInstruction.DribbleMore, "Dribble More"),
            (IpPlayerInstruction.DribbleLess, "Dribble Less"),
            (IpPlayerInstruction.ShootMoreOften, "Shoot More Often"),
            (IpPlayerInstruction.ShootLessOften, "Shoot Less Often"),
            (IpPlayerInstruction.GetFurtherForward, "Get Further Forward"),
            (IpPlayerInstruction.HoldPosition, "Hold Position"),
            (IpPlayerInstruction.RoamFromPosition, "Roam From Position"),
            (IpPlayerInstruction.MoveIntoChannels, "Move Into Channels"),
            (IpPlayerInstruction.StayWider, "Stay Wider"),
            (IpPlayerInstruction.CutInsideWithBall, "Cut Inside With Ball"),
            (IpPlayerInstruction.CrossMoreOften, "Cross More Often"),
        ];

        static (OopPlayerInstruction Flag, string Label)[] OopPiItems() =>
        [
            (OopPlayerInstruction.TackleHarder, "Tackle Harder"),
            (OopPlayerInstruction.EaseOffTackles, "Ease Off Tackles"),
            (OopPlayerInstruction.MarkTighter, "Mark Tighter"),
            (OopPlayerInstruction.TriggerPressMore, "Trigger Press More"),
            (OopPlayerInstruction.TriggerPressLess, "Trigger Press Less"),
            (OopPlayerInstruction.CloseDownMore, "Close Down More"),
        ];

        var ipWrap = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 3 };
        foreach (var (flag, label) in IpPiItems())
        {
            var cb = new CheckBox { FontSize = 11.5, MinHeight = 20 };
            Loc.Bind(cb, () => cb.Content = Loc.S(label));
            cb.IsCheckedChanged += (_, _) => OnIpPiToggled(flag, cb.IsChecked == true);
            tacticalIpPiBoxes[flag] = cb;
            ipWrap.Children.Add(cb);
        }

        var oopWrap = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 3 };
        foreach (var (flag, label) in OopPiItems())
        {
            var cb = new CheckBox { FontSize = 11.5, MinHeight = 20 };
            Loc.Bind(cb, () => cb.Content = Loc.S(label));
            cb.IsCheckedChanged += (_, _) => OnOopPiToggled(flag, cb.IsChecked == true);
            tacticalOopPiBoxes[flag] = cb;
            oopWrap.Children.Add(cb);
        }

        return new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 4, 0, 0),
            Children =
            {
                Loc.BindText(new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted }, "In Possession PI"),
                ipWrap,
                Loc.BindText(new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted, Margin = new Thickness(0, 4, 0, 0) }, "Out of Possession PI"),
                oopWrap,
            },
        };
    }

    Border BuildTeamInstructionsCard()
    {
        ComboBox EnumCombo<T>((T Value, string Label)[] items, Action<T> onChanged) where T : struct, Enum
        {
            var cb = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = items.Select(x => new TacticalEnumOption<T>(x.Value, x.Label)).ToArray(),
                SelectedIndex = 0,
            };
            cb.SelectionChanged += (_, _) =>
            {
                if (tacticalSuppressEvents || cb.SelectedItem is not TacticalEnumOption<T> opt) return;
                onChanged(opt.Value);
                RunTacticalSlotSearch();
            };
            return cb;
        }

        CheckBox BoolBox(string labelKey, Action<bool> onChanged)
        {
            var cb = new CheckBox { FontSize = 12 };
            Loc.Bind(cb, () => cb.Content = Loc.S(labelKey));
            cb.IsCheckedChanged += (_, _) =>
            {
                if (tacticalSuppressEvents) return;
                onChanged(cb.IsChecked == true);
                RunTacticalSlotSearch();
            };
            return cb;
        }

        tacticalPassDirectCombo = EnumCombo(
        [
            (PassingDirectness.MuchShorter, "Much Shorter"),
            (PassingDirectness.Shorter, "Shorter"),
            (PassingDirectness.Standard, "Standard"),
            (PassingDirectness.MoreDirect, "More Direct"),
            (PassingDirectness.MuchMoreDirect, "Much More Direct"),
        ], v => tacticalConfig.TeamInstructions.PassingDirectness = v);

        tacticalTempoCombo = EnumCombo(
        [
            (TempoSetting.MuchLower, "Much Lower"),
            (TempoSetting.Lower, "Lower"),
            (TempoSetting.Standard, "Standard"),
            (TempoSetting.Higher, "Higher"),
            (TempoSetting.MuchHigher, "Much Higher"),
        ], v => tacticalConfig.TeamInstructions.Tempo = v);

        tacticalCreativeCombo = EnumCombo(
        [
            (CreativeFreedom.BeMoreDisciplined, "Be More Disciplined"),
            (CreativeFreedom.Default, "Default"),
            (CreativeFreedom.BeMoreExpressive, "Be More Expressive"),
        ], v => tacticalConfig.TeamInstructions.CreativeFreedom = v);

        tacticalPlayOutBox = BoolBox("Play Out of Defence", v => tacticalConfig.TeamInstructions.PlayOutOfDefence = v);

        tacticalGkDistCombo = EnumCombo(
        [
            (GkDistribution.Default, "Default"),
            (GkDistribution.ShortRollOut, "Short Roll Out"),
            (GkDistribution.LongKicks, "Long Kicks"),
        ], v => tacticalConfig.TeamInstructions.GkDistribution = v);

        tacticalPosWonCombo = EnumCombo(
        [
            (WhenPossessionWon.Default, "Default"),
            (WhenPossessionWon.Counter, "Counter"),
            (WhenPossessionWon.HoldShape, "Hold Shape"),
        ], v => tacticalConfig.TeamInstructions.WhenPossessionWon = v);

        tacticalFocusPlayCombo = EnumCombo(
        [
            (FocusPlay.None, "None"),
            (FocusPlay.ThroughMiddle, "Through Middle"),
            (FocusPlay.DownFlanks, "Down Flanks"),
        ], v => tacticalConfig.TeamInstructions.FocusPlay = v);

        tacticalWidthCombo = EnumCombo(
        [
            (AttackingWidth.FairlyNarrow, "Fairly Narrow"),
            (AttackingWidth.Narrow, "Narrow"),
            (AttackingWidth.Standard, "Standard"),
            (AttackingWidth.Wide, "Wide"),
            (AttackingWidth.FairlyWide, "Fairly Wide"),
        ], v => tacticalConfig.TeamInstructions.AttackingWidth = v);

        tacticalPassSpaceBox = BoolBox("Pass Into Space", v => tacticalConfig.TeamInstructions.PassIntoSpace = v);
        tacticalDribbleMoreBox = BoolBox("Dribble More", v => tacticalConfig.TeamInstructions.DribbleMore = v);

        tacticalFlankSupportCombo = EnumCombo(
        [
            (FlankSupport.None, "None"),
            (FlankSupport.Overlap, "Overlap"),
            (FlankSupport.Underlap, "Underlap"),
        ], v => tacticalConfig.TeamInstructions.FlankSupport = v);

        tacticalCrossingCombo = EnumCombo(
        [
            (CrossingStyle.Default, "Default"),
            (CrossingStyle.LowCrosses, "Low Crosses"),
            (CrossingStyle.WhippedCrosses, "Whipped Crosses"),
            (CrossingStyle.FloatedCrosses, "Floated Crosses"),
        ], v => tacticalConfig.TeamInstructions.CrossingStyle = v);

        tacticalWorkBox = BoolBox("Work Ball Into Box", v => tacticalConfig.TeamInstructions.WorkBallIntoBox = v);

        var ipPage = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                SectionTitle("Passing & Tempo"),
                TiRow("Passing Directness", tacticalPassDirectCombo),
                TiRow("Tempo", tacticalTempoCombo),
                TiRow("Creative Freedom", tacticalCreativeCombo),

                SectionTitle("Build-Up & Transition Attack"),
                tacticalPlayOutBox,
                TiRow("GK Distribution", tacticalGkDistCombo),
                TiRow("When Possession Won", tacticalPosWonCombo),
                TiRow("Focus Play", tacticalFocusPlayCombo),

                SectionTitle("Chance Creation & Final Third"),
                TiRow("Attacking Width", tacticalWidthCombo),
                new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 12, Children = { tacticalPassSpaceBox, tacticalDribbleMoreBox, tacticalWorkBox } },
                TiRow("Flank Support", tacticalFlankSupportCombo),
                TiRow("Crossing Style", tacticalCrossingCombo),
            },
        };

        tacticalEngagementCombo = EnumCombo(
        [
            (LineOfEngagement.HighPress, "High Press"),
            (LineOfEngagement.MidBlock, "Mid Block"),
            (LineOfEngagement.LowBlock, "Low Block"),
        ], v => tacticalConfig.TeamInstructions.LineOfEngagement = v);

        tacticalPosLostCombo = EnumCombo(
        [
            (WhenPossessionLost.Default, "Default"),
            (WhenPossessionLost.CounterPress, "Counter-Press"),
            (WhenPossessionLost.Regroup, "Regroup"),
        ], v => tacticalConfig.TeamInstructions.WhenPossessionLost = v);

        tacticalPreventGkBox = BoolBox("Prevent Short GK Distribution", v => tacticalConfig.TeamInstructions.PreventShortGkDistribution = v);

        tacticalDefLineCombo = EnumCombo(
        [
            (DefensiveLineHeight.MuchLower, "Much Lower"),
            (DefensiveLineHeight.Lower, "Lower"),
            (DefensiveLineHeight.Standard, "Standard"),
            (DefensiveLineHeight.Higher, "Higher"),
            (DefensiveLineHeight.MuchHigher, "Much Higher"),
        ], v => tacticalConfig.TeamInstructions.DefensiveLine = v);

        tacticalTriggerPressCombo = EnumCombo(
        [
            (TriggerPressIntensity.MuchLessOften, "Much Less Often"),
            (TriggerPressIntensity.LessOften, "Less Often"),
            (TriggerPressIntensity.Standard, "Standard"),
            (TriggerPressIntensity.MoreOften, "More Often"),
            (TriggerPressIntensity.MuchMoreOften, "Much More Often"),
        ], v => tacticalConfig.TeamInstructions.TriggerPress = v);

        tacticalLineStepCombo = EnumCombo(
        [
            (DefensiveLineStep.Default, "Default"),
            (DefensiveLineStep.StepUpMore, "Step Up More"),
            (DefensiveLineStep.DropOffMore, "Drop Off More"),
        ], v => tacticalConfig.TeamInstructions.DefensiveLineStep = v);

        tacticalTrapCombo = EnumCombo(
        [
            (PressingTrap.None, "None"),
            (PressingTrap.TrapOutside, "Trap Outside"),
            (PressingTrap.TrapInside, "Trap Inside"),
        ], v => tacticalConfig.TeamInstructions.PressingTrap = v);

        tacticalTacklingCombo = EnumCombo(
        [
            (TacklingInstruction.Default, "Default"),
            (TacklingInstruction.GetStuckIn, "Get Stuck In"),
            (TacklingInstruction.StayOnFeet, "Stay On Feet"),
        ], v => tacticalConfig.TeamInstructions.Tackling = v);

        var oopPage = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                SectionTitle("Line of Engagement & Transition Defence"),
                TiRow("Line of Engagement", tacticalEngagementCombo),
                TiRow("When Possession Lost", tacticalPosLostCombo),
                tacticalPreventGkBox,

                SectionTitle("Pressing & Defensive Line"),
                TiRow("Defensive Line", tacticalDefLineCombo),
                TiRow("Trigger Press", tacticalTriggerPressCombo),
                TiRow("Defensive Line Step", tacticalLineStepCombo),

                SectionTitle("Pressing Trap & Tackling"),
                TiRow("Pressing Trap", tacticalTrapCombo),
                TiRow("Tackling", tacticalTacklingCombo),
            },
        };

        var tabs = UiKit.OptionTabs(
        [
            ("In Possession (IP)", ipPage),
            ("Out of Possession (OOP)", oopPage),
        ]);

        // IP / OOP Weight Slider + 3 quick buttons
        tacticalIpWeightLabel = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        tacticalIpWeightSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Value = Math.Round(tacticalConfig.IpWeight * 100),
        };
        tacticalIpWeightSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || tacticalSuppressEvents) return;
            tacticalConfig.IpWeight = (float)(tacticalIpWeightSlider.Value / 100.0);
            UpdateTacticalWeightLabel();
            RunTacticalSlotSearch();
        };

        Button WeightPresetBtn(string key, int ipPct)
        {
            var b = Loc.BindContent(new Button { Height = 23, MinHeight = 23, Padding = new Thickness(7, 0), FontSize = 11.5 }, key);
            b.Click += (_, _) =>
            {
                tacticalConfig.IpWeight = ipPct / 100f;
                tacticalSuppressEvents = true;
                if (tacticalIpWeightSlider is not null) tacticalIpWeightSlider.Value = ipPct;
                tacticalSuppressEvents = false;
                UpdateTacticalWeightLabel();
                RunTacticalSlotSearch();
            };
            return b;
        }

        var weightHeader = UiKit.ActionRow(
            Loc.BindText(new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, "Phase Weight (IP / OOP)"),
            tacticalIpWeightLabel);

        var weightButtons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 5,
            Children =
            {
                WeightPresetBtn("Possession 65/35", 65),
                WeightPresetBtn("Balanced 50/50", 50),
                WeightPresetBtn("Counter 35/65", 35),
            },
        };

        var body = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(10, 8),
            Children =
            {
                tabs,
                new Border
                {
                    BorderBrush = UiKit.BorderSubtle,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 8, 0, 0),
                    Child = new StackPanel { Spacing = 4, Children = { weightHeader, tacticalIpWeightSlider, weightButtons } },
                },
            },
        };
        return UiKit.Card("Team Instructions", body);

        static TextBlock SectionTitle(string key) => Loc.BindText(new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeight.Bold,
            Foreground = UiKit.TextMuted,
            Margin = new Thickness(0, 4, 0, 0),
        }, key);

        static Grid TiRow(string key, Control control)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("155,*"), ColumnSpacing = 8 };
            var lbl = Loc.BindText(new TextBlock
            {
                FontSize = 12,
                Foreground = UiKit.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            }, key);
            Grid.SetColumn(lbl, 0);
            Grid.SetColumn(control, 1);
            g.Children.Add(lbl);
            g.Children.Add(control);
            return g;
        }
    }

    Control BuildRightScoutColumn()
    {
        tacticalSourceCombo = new ComboBox
        {
            MinWidth = 130,
            ItemsSource = new TacticalEnumOption<TacticalPlayerSource>[]
            {
                new(TacticalPlayerSource.AllDb, "All DB"),
                new(TacticalPlayerSource.MyClub, "My Club"),
                new(TacticalPlayerSource.FreeAgent, "Free Agents"),
                new(TacticalPlayerSource.ContractExpiring6Months, "Expiring ≤ 6m"),
            },
            SelectedIndex = 0,
        };
        tacticalSourceCombo.SelectionChanged += (_, _) => { if (!tacticalSuppressEvents) RunTacticalSlotSearch(); };

        tacticalMaxAgeBox = SmallFilterInput(52, "26");
        tacticalMinCaBox = SmallFilterInput(52, "120");
        tacticalMinPaBox = SmallFilterInput(52, "140");
        tacticalMaxWageBox = SmallFilterInput(86, "100000");

        tacticalMaxWageLabel = new TextBlock
        {
            Foreground = UiKit.TextSecondary,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Loc.Bind(tacticalMaxWageLabel, UpdateTacticalWageLabel);

        foreach (var box in new[] { tacticalMaxAgeBox, tacticalMinCaBox, tacticalMinPaBox, tacticalMaxWageBox })
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    RunTacticalSlotSearch();
                    e.Handled = true;
                }
            };
        }

        var searchBtn = Loc.BindContent(new Button { Classes = { "accent" }, Height = 26, Padding = new Thickness(10, 0) }, "Find Similar");
        searchBtn.Click += (_, _) => RunTacticalSlotSearch();

        var resetBtn = Loc.BindContent(new Button { Height = 26, Padding = new Thickness(8, 0) }, "Reset Filters");
        resetBtn.Click += (_, _) => ResetTacticalFilters();

        tacticalRetrainBox = new CheckBox { IsChecked = tacticalConfig.AllowPositionRetraining, FontSize = 12 };
        Loc.Bind(tacticalRetrainBox, () => tacticalRetrainBox.Content = Loc.S("Allow position retraining"));
        tacticalRetrainBox.IsCheckedChanged += (_, _) =>
        {
            if (tacticalSuppressEvents) return;
            tacticalConfig.AllowPositionRetraining = tacticalRetrainBox.IsChecked == true;
            RunTacticalSlotSearch();
        };

        tacticalTraitsBox = new CheckBox { IsChecked = tacticalConfig.IncludeTraits, FontSize = 12 };
        Loc.Bind(tacticalTraitsBox, () => tacticalTraitsBox.Content = Loc.S("Include Player Traits"));
        tacticalTraitsBox.IsCheckedChanged += (_, _) =>
        {
            if (tacticalSuppressEvents) return;
            tacticalConfig.IncludeTraits = tacticalTraitsBox.IsChecked == true;
            RunTacticalSlotSearch();
        };

        tacticalHiddenBox = new CheckBox { IsChecked = tacticalConfig.IncludeHiddenAndPersonality, FontSize = 12 };
        Loc.Bind(tacticalHiddenBox, () => tacticalHiddenBox.Content = Loc.S("Include Hidden & Personality"));
        tacticalHiddenBox.IsCheckedChanged += (_, _) =>
        {
            if (tacticalSuppressEvents) return;
            tacticalConfig.IncludeHiddenAndPersonality = tacticalHiddenBox.IsChecked == true;
            RunTacticalSlotSearch();
        };

        tacticalStatusLabel = new TextBlock
        {
            Foreground = UiKit.TextMuted,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var filterRow1 = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 5,
            Children =
            {
                LabeledInline("Source", tacticalSourceCombo),
                LabeledInline("Max Age", tacticalMaxAgeBox),
                LabeledInline("Min CA", tacticalMinCaBox),
                LabeledInline("Min PA", tacticalMinPaBox),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { tacticalMaxWageLabel, tacticalMaxWageBox } },
                searchBtn,
                resetBtn,
            },
        };

        var filterRow2 = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 12,
            LineSpacing = 4,
            Margin = new Thickness(0, 5, 0, 0),
            Children = { tacticalRetrainBox, tacticalTraitsBox, tacticalHiddenBox },
        };

        var filterBar = new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8),
            Child = new StackPanel { Children = { filterRow1, filterRow2, tacticalStatusLabel } },
        };

        // Best XI DataGrid (hidden until Auto Pick Best XI is clicked)
        tacticalBestXiGrid = ToolGrid.Create();
        tacticalBestXiGrid.SelectionMode = DataGridSelectionMode.Single;
        tacticalBestXiGrid.Height = 220;
        tacticalBestXiGrid.Columns.Add(ToolGrid.Text<TacticalBestXiRow>("Slot", r => r.SlotText, 44, "Slot"));
        tacticalBestXiGrid.Columns.Add(ToolGrid.Text<TacticalBestXiRow>("IP → OOP", r => r.PhasePositions, 108, "IP → OOP"));
        tacticalBestXiGrid.Columns.Add(ToolGrid.StarText<TacticalBestXiRow>("Name", r => r.PlayerName, 1.3, 130, "Player name", bold: true));
        tacticalBestXiGrid.Columns.Add(ToolGrid.Number<TacticalBestXiRow>("Total %", r => r.TotalText, 68, "Overall tactical fit score (0–100%)"));
        tacticalBestXiGrid.Columns.Add(ToolGrid.Number<TacticalBestXiRow>("IP %", r => r.IpText, 60, "In-Possession fit score (0–100%)"));
        tacticalBestXiGrid.Columns.Add(ToolGrid.Number<TacticalBestXiRow>("OOP %", r => r.OopText, 60, "Out-of-Possession fit score (0–100%)"));
        tacticalBestXiGrid.Columns.Add(ToolGrid.Number<TacticalBestXiRow>("CA/PA", r => r.CaPaText, 68, "Current Ability / Potential Ability"));

        tacticalBestXiGrid.SelectionChanged += (_, _) =>
        {
            if (tacticalSuppressEvents || tacticalBestXiGrid.SelectedItem is not TacticalBestXiRow row) return;
            if (row.SlotIndex != tacticalSelectedSlotIndex)
            {
                tacticalSelectedSlotIndex = row.SlotIndex;
                RenderTacticalPitch();
                SyncTacticalSlotPanel();
                RunTacticalSlotSearch();
            }
        };
        tacticalBestXiGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && tacticalBestXiGrid.SelectedItem is TacticalBestXiRow { Player: { } p })
                ShowDetailTab(p);
        };

        tacticalBestXiSummary = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.Brush("#4ADE80"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        tacticalBestXiCard = UiKit.Card("Best XI Lineup", tacticalBestXiGrid, rightHeader: tacticalBestXiSummary);
        tacticalBestXiCard.IsVisible = false;

        // Top 50 Candidates DataGrid
        tacticalCandidatesGrid = ToolGrid.Create();
        tacticalCandidatesGrid.SelectionMode = DataGridSelectionMode.Single;
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("Total %", r => r.TotalText, 70, "Overall tactical fit score (0–100%)"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("IP %", r => r.IpText, 60, "In-Possession fit score (0–100%)"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("OOP %", r => r.OopText, 60, "Out-of-Possession fit score (0–100%)"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("Trait/Risk", r => r.TraitRiskBadge, 84, "Net adjustment from Preferred Moves traits and Hidden/Personality attributes", r => r.TraitRiskTooltip));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("Tac Fam %", r => r.TacFamText, 72, "Average Player Tactical Understanding from live RAM (reference only, not included in score)"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.StarText<TacticalCandidateRow>("Name", r => r.Name, 1.35, 130, "Player name", bold: true));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("Age", r => r.AgeText, 46, "Age"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.StarText<TacticalCandidateRow>("Club", r => r.Club, 1.0, 105, "Current club"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Text<TacticalCandidateRow>("Pos", r => r.Position, 96, "Positions rated 15 or more"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("CA/PA", r => r.CaPaText, 68, "Current Ability / Potential Ability"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Number<TacticalCandidateRow>("Wage", r => r.WageText, 95, "Weekly wage"));
        tacticalCandidatesGrid.Columns.Add(ToolGrid.Text<TacticalCandidateRow>("Contract Expires", r => r.ContractExpiresText, 98, "Contract expiry date"));

        ToolGrid.EnableSort(tacticalCandidatesGrid, new Dictionary<string, Func<TacticalCandidateRow, IComparable?>>
        {
            ["Total %"] = r => r.Fit.TotalFit,
            ["IP %"] = r => r.Fit.IpFit,
            ["OOP %"] = r => r.Fit.OopFit,
            ["Trait/Risk"] = r => r.Fit.TraitDelta + r.Fit.HiddenDelta,
            ["Tac Fam %"] = r => r.Fit.TacticalFamiliarityPct,
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Age"] = r => r.ResolvedAge,
            ["Club"] = r => r.Club.ToLowerInvariant(),
            ["Pos"] = r => r.Position.ToLowerInvariant(),
            ["CA/PA"] = r => r.Player.CurrentAbility,
            ["Wage"] = r => r.Player.Contract?.Wage ?? -1,
            ["Contract Expires"] = r => r.Player.Contract?.Expires,
        });

        tacticalCandidatesGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && tacticalCandidatesGrid.SelectedItem is TacticalCandidateRow row)
                ShowDetailTab(row.Player);
        };
        tacticalCandidatesGrid.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && tacticalCandidatesGrid.SelectedItem is TacticalCandidateRow row)
            {
                ShowDetailTab(row.Player);
                e.Handled = true;
            }
        };
        AttachPlayerContextMenu(tacticalCandidatesGrid, item => (item as TacticalCandidateRow)?.Player, RunTacticalSlotSearch);

        var candidatesCard = UiKit.Card("Top 50 Candidates", tacticalCandidatesGrid, fill: true);

        var rightDock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(filterBar, Dock.Top);
        rightDock.Children.Add(filterBar);

        var bestXiWrap = new Border { Margin = new Thickness(0, 8, 0, 0), Child = tacticalBestXiCard };
        DockPanel.SetDock(bestXiWrap, Dock.Top);
        rightDock.Children.Add(bestXiWrap);

        var candWrap = new Border { Margin = new Thickness(0, 8, 0, 0), Child = candidatesCard };
        rightDock.Children.Add(candWrap);

        return rightDock;

        static TextBox SmallFilterInput(double width, string watermark) => new()
        {
            Width = width,
            MinHeight = 26,
            Height = 26,
            Watermark = watermark,
            VerticalAlignment = VerticalAlignment.Center,
        };

        static StackPanel LabeledInline(string key, Control control)
        {
            var tb = new TextBlock
            {
                Foreground = UiKit.TextSecondary,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Loc.BindText(tb, key);
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { tb, control },
            };
        }
    }

    static StackPanel LabeledStack(string key, Control control)
    {
        var tb = Loc.BindText(new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextMuted,
            Margin = new Thickness(0, 0, 0, 2),
        }, key);
        return new StackPanel { Children = { tb, control } };
    }

    void OnPitchCellClicked(CellId cell)
    {
        int occupant = FindSlotAtCell(cell, tacticalPitchPhase);

        if (occupant >= 0)
        {
            if (tacticalSwapMode && occupant != tacticalSelectedSlotIndex && tacticalSelectedSlotIndex > 0 && occupant > 0)
            {
                if (tacticalConfig.MoveOrSwapSlot(tacticalSelectedSlotIndex, cell, tacticalPitchPhase, GetTacticalCatalog()))
                {
                    tacticalSelectedSlotIndex = occupant;
                    tacticalSwapMode = false;
                    tacticalBestXi = null;
                    if (tacticalBestXiCard is not null) tacticalBestXiCard.IsVisible = false;
                    RenderTacticalPitch();
                    SyncTacticalSlotPanel();
                    RunTacticalSlotSearch();
                    return;
                }
            }

            tacticalSelectedSlotIndex = occupant;
            tacticalSwapMode = false;
            RenderTacticalPitch();
            SyncTacticalSlotPanel();
            RunTacticalSlotSearch();
            return;
        }

        // Empty cell: move selected outfield slot here
        if (tacticalSelectedSlotIndex > 0 && cell != CellId.GK)
        {
            if (tacticalConfig.MoveOrSwapSlot(tacticalSelectedSlotIndex, cell, tacticalPitchPhase, GetTacticalCatalog()))
            {
                tacticalSwapMode = false;
                tacticalBestXi = null;
                if (tacticalBestXiCard is not null) tacticalBestXiCard.IsVisible = false;
                RenderTacticalPitch();
                SyncTacticalSlotPanel();
                RunTacticalSlotSearch();
            }
        }
    }

    int FindSlotAtCell(CellId cell, PossessionPhase phase)
    {
        for (int i = 0; i < tacticalConfig.Slots.Count; i++)
        {
            CellId c = phase == PossessionPhase.InPossession ? tacticalConfig.Slots[i].IpCell : tacticalConfig.Slots[i].OopCell;
            if (c == cell) return i;
        }
        return -1;
    }

    void RenderTacticalPitch()
    {
        if (tacticalPitchIpBtn is not null)
        {
            bool ip = tacticalPitchPhase == PossessionPhase.InPossession;
            tacticalPitchIpBtn.Background = ip ? UiKit.AccentSoft : UiKit.Surface;
            tacticalPitchIpBtn.BorderBrush = ip ? UiKit.AccentBorder : UiKit.BorderControl;
            tacticalPitchIpBtn.Foreground = ip ? UiKit.TextPrimary : UiKit.TextSecondary;
            tacticalPitchIpBtn.FontWeight = ip ? FontWeight.SemiBold : FontWeight.Normal;
        }
        if (tacticalPitchOopBtn is not null)
        {
            bool oop = tacticalPitchPhase == PossessionPhase.OutOfPossession;
            tacticalPitchOopBtn.Background = oop ? UiKit.AccentSoft : UiKit.Surface;
            tacticalPitchOopBtn.BorderBrush = oop ? UiKit.AccentBorder : UiKit.BorderControl;
            tacticalPitchOopBtn.Foreground = oop ? UiKit.TextPrimary : UiKit.TextSecondary;
            tacticalPitchOopBtn.FontWeight = oop ? FontWeight.SemiBold : FontWeight.Normal;
        }
        if (tacticalSwapBtn is not null)
        {
            tacticalSwapBtn.Background = tacticalSwapMode ? UiKit.AccentSoft : UiKit.Surface;
            tacticalSwapBtn.BorderBrush = tacticalSwapMode ? UiKit.AccentBorder : UiKit.BorderControl;
            tacticalSwapBtn.Foreground = tacticalSwapMode ? UiKit.TextPrimary : UiKit.TextSecondary;
        }

        foreach (var spec in PitchGrid.Cells)
        {
            var btn = tacticalCellButtons[(int)spec.Id];
            if (btn is null) continue;

            int slotIdx = FindSlotAtCell(spec.Id, tacticalPitchPhase);
            if (slotIdx < 0)
            {
                btn.Background = UiKit.Brush("#0E1B18");
                btn.BorderBrush = UiKit.Brush("#1A4339");
                btn.Content = new TextBlock
                {
                    Text = spec.Code,
                    FontSize = 10.5,
                    Foreground = UiKit.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTip.SetTip(btn, spec.Code);
                continue;
            }

            var slot = tacticalConfig.Slots[slotIdx];
            bool selected = slotIdx == tacticalSelectedSlotIndex;
            string roleId = tacticalPitchPhase == PossessionPhase.InPossession ? slot.IpRoleCode : slot.OopRoleCode;
            string roleShort = AbbreviateRole(roleId);
            string? assignedName = tacticalBestXi is { } xi && slotIdx < xi.Assignments.Count
                ? xi.Assignments[slotIdx].Fit?.Player.DisplayName
                : null;

            btn.Background = selected ? UiKit.AccentSoft : UiKit.SurfaceHeader;
            btn.BorderBrush = selected ? UiKit.Accent : UiKit.BorderControl;

            var stack = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = $"#{slot.SlotNumber} {spec.Code}·{roleShort}",
                FontSize = 10.5,
                FontWeight = FontWeight.Bold,
                Foreground = selected ? UiKit.TextPrimary : UiKit.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrEmpty(assignedName))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = assignedName,
                    FontSize = 9.5,
                    Foreground = UiKit.Brush("#4ADE80"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 74,
                });
            }
            btn.Content = stack;
            ToolTip.SetTip(btn, $"#{slot.SlotNumber} {spec.Code} — {Loc.S(ContractLabels.Spaced(roleId))}");
        }
    }

    void SyncTacticalSlotHeaderText()
    {
        if (tacticalSlotTitle is null || (uint)tacticalSelectedSlotIndex >= (uint)tacticalConfig.Slots.Count) return;
        var slot = tacticalConfig.Slots[tacticalSelectedSlotIndex];
        tacticalSlotTitle.Text = $"{Loc.F("Slot #{0} Config", slot.SlotNumber)} ({PitchGrid.Get(slot.IpCell).Code} → {PitchGrid.Get(slot.OopCell).Code})";
    }

    void SyncTacticalSlotPanel()
    {
        if ((uint)tacticalSelectedSlotIndex >= (uint)tacticalConfig.Slots.Count) return;
        var slot = tacticalConfig.Slots[tacticalSelectedSlotIndex];
        var catalog = GetTacticalCatalog();

        tacticalSuppressEvents = true;
        try
        {
            SyncTacticalSlotHeaderText();

            if (tacticalIpRoleCombo is not null)
            {
                string ipGroup = PitchGrid.Get(slot.IpCell).PositionGroup;
                var ipRoles = catalog.ByGroup(ipGroup, PossessionPhase.InPossession)
                    .Select(r => new TacticalRoleOption(r, ContractLabels.Spaced(r.Id)))
                    .ToArray();
                tacticalIpRoleCombo.ItemsSource = ipRoles;
                int idx = Array.FindIndex(ipRoles, r => r.Role.Id == slot.IpRoleCode);
                tacticalIpRoleCombo.SelectedIndex = idx >= 0 ? idx : (ipRoles.Length > 0 ? 0 : -1);
            }

            if (tacticalOopRoleCombo is not null)
            {
                string oopGroup = PitchGrid.Get(slot.OopCell).PositionGroup;
                var oopRoles = catalog.ByGroup(oopGroup, PossessionPhase.OutOfPossession)
                    .Select(r => new TacticalRoleOption(r, ContractLabels.Spaced(r.Id)))
                    .ToArray();
                tacticalOopRoleCombo.ItemsSource = oopRoles;
                int idx = Array.FindIndex(oopRoles, r => r.Role.Id == slot.OopRoleCode);
                tacticalOopRoleCombo.SelectedIndex = idx >= 0 ? idx : (oopRoles.Length > 0 ? 0 : -1);
            }

            foreach (var (flag, box) in tacticalIpPiBoxes)
                box.IsChecked = (slot.IpPlayerInstructions & flag) != 0;

            foreach (var (flag, box) in tacticalOopPiBoxes)
                box.IsChecked = (slot.OopPlayerInstructions & flag) != 0;
        }
        finally
        {
            tacticalSuppressEvents = false;
        }
    }

    void OnIpPiToggled(IpPlayerInstruction flag, bool enabled)
    {
        if (tacticalSuppressEvents || (uint)tacticalSelectedSlotIndex >= (uint)tacticalConfig.Slots.Count) return;
        var slot = tacticalConfig.Slots[tacticalSelectedSlotIndex];
        if (enabled)
        {
            slot.IpPlayerInstructions |= flag;
            IpPlayerInstruction conflict = flag switch
            {
                IpPlayerInstruction.ShorterPassing => IpPlayerInstruction.MoreDirectPasses,
                IpPlayerInstruction.MoreDirectPasses => IpPlayerInstruction.ShorterPassing,
                IpPlayerInstruction.DribbleMore => IpPlayerInstruction.DribbleLess,
                IpPlayerInstruction.DribbleLess => IpPlayerInstruction.DribbleMore,
                IpPlayerInstruction.ShootMoreOften => IpPlayerInstruction.ShootLessOften,
                IpPlayerInstruction.ShootLessOften => IpPlayerInstruction.ShootMoreOften,
                IpPlayerInstruction.GetFurtherForward => IpPlayerInstruction.HoldPosition,
                IpPlayerInstruction.HoldPosition => IpPlayerInstruction.GetFurtherForward,
                IpPlayerInstruction.StayWider => IpPlayerInstruction.CutInsideWithBall,
                IpPlayerInstruction.CutInsideWithBall => IpPlayerInstruction.StayWider,
                _ => IpPlayerInstruction.None,
            };
            if (conflict != IpPlayerInstruction.None)
            {
                slot.IpPlayerInstructions &= ~conflict;
                tacticalSuppressEvents = true;
                if (tacticalIpPiBoxes.TryGetValue(conflict, out var other)) other.IsChecked = false;
                tacticalSuppressEvents = false;
            }
        }
        else
        {
            slot.IpPlayerInstructions &= ~flag;
        }
        RunTacticalSlotSearch();
    }

    void OnOopPiToggled(OopPlayerInstruction flag, bool enabled)
    {
        if (tacticalSuppressEvents || (uint)tacticalSelectedSlotIndex >= (uint)tacticalConfig.Slots.Count) return;
        var slot = tacticalConfig.Slots[tacticalSelectedSlotIndex];
        if (enabled)
        {
            slot.OopPlayerInstructions |= flag;
            OopPlayerInstruction conflict = flag switch
            {
                OopPlayerInstruction.TackleHarder => OopPlayerInstruction.EaseOffTackles,
                OopPlayerInstruction.EaseOffTackles => OopPlayerInstruction.TackleHarder,
                OopPlayerInstruction.TriggerPressMore => OopPlayerInstruction.TriggerPressLess,
                OopPlayerInstruction.TriggerPressLess => OopPlayerInstruction.TriggerPressMore,
                _ => OopPlayerInstruction.None,
            };
            if (conflict != OopPlayerInstruction.None)
            {
                slot.OopPlayerInstructions &= ~conflict;
                tacticalSuppressEvents = true;
                if (tacticalOopPiBoxes.TryGetValue(conflict, out var other)) other.IsChecked = false;
                tacticalSuppressEvents = false;
            }
        }
        else
        {
            slot.OopPlayerInstructions &= ~flag;
        }
        RunTacticalSlotSearch();
    }

    void SyncTacticalTeamInstructions()
    {
        var ti = tacticalConfig.TeamInstructions;
        tacticalSuppressEvents = true;
        try
        {
            SelectEnum(tacticalPassDirectCombo, ti.PassingDirectness);
            SelectEnum(tacticalTempoCombo, ti.Tempo);
            SelectEnum(tacticalCreativeCombo, ti.CreativeFreedom);
            if (tacticalPlayOutBox is not null) tacticalPlayOutBox.IsChecked = ti.PlayOutOfDefence;
            SelectEnum(tacticalGkDistCombo, ti.GkDistribution);
            SelectEnum(tacticalPosWonCombo, ti.WhenPossessionWon);
            SelectEnum(tacticalFocusPlayCombo, ti.FocusPlay);
            SelectEnum(tacticalWidthCombo, ti.AttackingWidth);
            if (tacticalPassSpaceBox is not null) tacticalPassSpaceBox.IsChecked = ti.PassIntoSpace;
            if (tacticalDribbleMoreBox is not null) tacticalDribbleMoreBox.IsChecked = ti.DribbleMore;
            SelectEnum(tacticalFlankSupportCombo, ti.FlankSupport);
            SelectEnum(tacticalCrossingCombo, ti.CrossingStyle);
            if (tacticalWorkBox is not null) tacticalWorkBox.IsChecked = ti.WorkBallIntoBox;

            SelectEnum(tacticalEngagementCombo, ti.LineOfEngagement);
            SelectEnum(tacticalPosLostCombo, ti.WhenPossessionLost);
            if (tacticalPreventGkBox is not null) tacticalPreventGkBox.IsChecked = ti.PreventShortGkDistribution;
            SelectEnum(tacticalDefLineCombo, ti.DefensiveLine);
            SelectEnum(tacticalTriggerPressCombo, ti.TriggerPress);
            SelectEnum(tacticalLineStepCombo, ti.DefensiveLineStep);
            SelectEnum(tacticalTrapCombo, ti.PressingTrap);
            SelectEnum(tacticalTacklingCombo, ti.Tackling);

            if (tacticalIpWeightSlider is not null)
                tacticalIpWeightSlider.Value = Math.Round(tacticalConfig.IpWeight * 100);
            if (tacticalRetrainBox is not null)
                tacticalRetrainBox.IsChecked = tacticalConfig.AllowPositionRetraining;
            if (tacticalTraitsBox is not null)
                tacticalTraitsBox.IsChecked = tacticalConfig.IncludeTraits;
            if (tacticalHiddenBox is not null)
                tacticalHiddenBox.IsChecked = tacticalConfig.IncludeHiddenAndPersonality;
            UpdateTacticalWeightLabel();
        }
        finally
        {
            tacticalSuppressEvents = false;
        }

        static void SelectEnum<T>(ComboBox? cb, T val) where T : struct, Enum
        {
            if (cb?.ItemsSource is not TacticalEnumOption<T>[] items) return;
            int idx = Array.FindIndex(items, x => EqualityComparer<T>.Default.Equals(x.Value, val));
            cb.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }

    void ApplyFormationConfig(TacticalFormationConfig next)
    {
        tacticalConfig = next;
        tacticalSelectedSlotIndex = 0;
        tacticalSwapMode = false;
        tacticalBestXi = null;
        if (tacticalBestXiCard is not null) tacticalBestXiCard.IsVisible = false;
        RenderTacticalPitch();
        SyncTacticalSlotPanel();
        SyncTacticalTeamInstructions();
        RunTacticalSlotSearch();
    }

    void UpdateTacticalWeightLabel()
    {
        if (tacticalIpWeightLabel is null) return;
        int ip = (int)Math.Round(tacticalConfig.IpWeight * 100);
        tacticalIpWeightLabel.Text = Loc.F("IP {0}% / OOP {1}%", ip, 100 - ip);
    }

    void UpdateTacticalWageLabel()
    {
        if (tacticalMaxWageLabel is null) return;
        tacticalMaxWageLabel.Text = Loc.F("Max Wage ({0})", CurrencySetting.Current.Symbol);
    }

    void ResolveHumanTeamAndClub()
    {
        tacticalMyClubAddress = null;
        tacticalHumanTeamAddress = null;
        if (backend.State.Status != ConnectionStatus.Connected || backend.SaveChanged || backend.Data is not { } data)
            return;

        foreach (var manager in ReadCurrentHumanManagers(data.Session))
        {
            tacticalMyClubAddress ??= manager.Club?.Address;
            tacticalHumanTeamAddress ??= manager.TeamAddress != 0 ? manager.TeamAddress : null;
            if (tacticalMyClubAddress is not null && tacticalHumanTeamAddress is not null)
                break;
        }
    }

    void UpdateTacticalImportButtonState()
    {
        if (tacticalImportActiveBtn is null) return;
        bool canImport = backend.State.Status == ConnectionStatus.Connected
            && !backend.SaveChanged
            && backend.Data is { } data
            && data.Session.Profile.TeamTactics is not null
            && tacticalHumanTeamAddress is > 0;
        tacticalImportActiveBtn.IsEnabled = canImport;
    }

    void ImportActiveTacticTi()
    {
        if (backend.State.Status != ConnectionStatus.Connected || backend.SaveChanged || backend.Data is not { } data)
            return;

        ResolveHumanTeamAndClub();
        if (tacticalHumanTeamAddress is not { } teamAddr || teamAddr == 0)
        {
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("No human-managed active tactic found in RAM.");
            return;
        }

        var reader = new TeamTacticalUnderstanding(data.Session.Memory, data.Session.Profile, data.Session.ModuleBase);
        if (tacticalConfig.TeamInstructions.ImportFromActiveTactic(reader, teamAddr))
        {
            SyncTacticalTeamInstructions();
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("Imported Team Instructions from active tactic.");
            RunTacticalSlotSearch();
        }
        else if (tacticalStatusLabel is not null)
        {
            tacticalStatusLabel.Text = Loc.S("No human-managed active tactic found in RAM.");
        }
    }

    async Task SaveTacticalJsonAsync()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.S("Save Tactical Setup"),
                SuggestedFileName = "tactical-scout-setup.json",
                DefaultExtension = "json",
                FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
            });
            if (file is null) return;
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, Encoding.UTF8);
            await writer.WriteAsync(tacticalConfig.ToJson());
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("Saved tactical setup to JSON.");
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    async Task LoadTacticalJsonAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.S("Load Tactical Setup"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8, true);
            string json = await reader.ReadToEndAsync();
            var loaded = TacticalFormationConfig.FromJson(json);
            ApplyFormationConfig(loaded);
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("Loaded tactical setup from JSON.");
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void ResetTacticalFilters()
    {
        tacticalSuppressEvents = true;
        try
        {
            if (tacticalSourceCombo is not null) tacticalSourceCombo.SelectedIndex = 0;
            if (tacticalMaxAgeBox is not null) tacticalMaxAgeBox.Text = "";
            if (tacticalMinCaBox is not null) tacticalMinCaBox.Text = "";
            if (tacticalMinPaBox is not null) tacticalMinPaBox.Text = "";
            if (tacticalMaxWageBox is not null) tacticalMaxWageBox.Text = "";
        }
        finally
        {
            tacticalSuppressEvents = false;
        }
        RunTacticalSlotSearch();
    }

    TacticalMarketFilter BuildTacticalMarketFilter()
    {
        var source = (tacticalSourceCombo?.SelectedItem as TacticalEnumOption<TacticalPlayerSource>)?.Value ?? TacticalPlayerSource.AllDb;
        if (source == TacticalPlayerSource.MyClub && tacticalMyClubAddress is null)
            ResolveHumanTeamAndClub();

        long? maxWageDisplay = ParseOptionalLong(tacticalMaxWageBox?.Text);
        long? maxWagePounds = maxWageDisplay is { } disp ? CurrencySetting.FromDisplay(disp) : null;

        return new TacticalMarketFilter
        {
            Source = source,
            MyClubAddress = tacticalMyClubAddress,
            MaxAge = ParseOptionalInt(tacticalMaxAgeBox?.Text),
            MinCa = ParseOptionalShort(tacticalMinCaBox?.Text),
            MinPa = ParseOptionalShort(tacticalMinPaBox?.Text),
            MaxWage = maxWagePounds,
            GameDate = backend.GameDate,
        };
    }

    TacticalScoutService CreateTacticalService()
    {
        Func<PlayerRecord, double?>? famReader = null;
        if (backend.State.Status == ConnectionStatus.Connected && !backend.SaveChanged && backend.Data is { } data)
        {
            var reader = new PlayerTacticalUnderstanding(data.Session.Memory, data.Session.Profile, data.Session.ModuleBase);
            famReader = TacticalScoutService.CreateFamiliarityReader(reader);
        }
        return new TacticalScoutService(GetTacticalCatalog(), famReader);
    }

    async void RunTacticalSlotSearch()
    {
        if (tacticalCandidatesGrid is null) return;
        var pool = MoneyballPlayerPool();
        if (pool.Count == 0 || backend.State.Status != ConnectionStatus.Connected)
        {
            ToolGrid.SetItems(tacticalCandidatesGrid, Array.Empty<TacticalCandidateRow>());
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("Load Game to scan players with Tactical Scout.");
            return;
        }

        var configSnapshot = tacticalConfig.Clone();
        int slotIdx = Math.Clamp(tacticalSelectedSlotIndex, 0, configSnapshot.Slots.Count - 1);
        var filter = BuildTacticalMarketFilter();
        var gameDate = backend.GameDate;
        var service = CreateTacticalService();

        var result = await tacticalLatestSearch.RunAsync(ct =>
        {
            var sw = Stopwatch.StartNew();
            var matches = service.FindBestFitsForSlot(pool, configSnapshot, slotIdx, filter, 50, ct);
            sw.Stop();
            var outRows = new TacticalCandidateRow[matches.Count];
            for (int i = 0; i < matches.Count; i++)
                outRows[i] = new TacticalCandidateRow(matches[i], gameDate);
            return new TacticalSlotSearchResult(outRows, sw.Elapsed.TotalMilliseconds, pool.Count, slotIdx, configSnapshot.Slots[slotIdx]);
        }, TimeSpan.Zero);

        if (result is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            ToolGrid.SetItems(tacticalCandidatesGrid, result.Rows);
            if (tacticalStatusLabel is not null)
            {
                tacticalStatusLabel.Text = Loc.F(
                    "Top {0:N0} for Slot #{1} ({2} → {3}) · scanned {4:N0} players in {5:0.0} ms",
                    result.Rows.Length,
                    result.Slot.SlotNumber,
                    PitchGrid.Get(result.Slot.IpCell).Code,
                    PitchGrid.Get(result.Slot.OopCell).Code,
                    result.Scanned,
                    result.ElapsedMs);
            }
        });
    }

    async void RunBestXiSearch()
    {
        if (tacticalBestXiGrid is null || tacticalBestXiCard is null) return;
        var pool = MoneyballPlayerPool();
        if (pool.Count == 0 || backend.State.Status != ConnectionStatus.Connected)
        {
            if (tacticalStatusLabel is not null)
                tacticalStatusLabel.Text = Loc.S("Load Game to scan players with Tactical Scout.");
            return;
        }

        var configSnapshot = tacticalConfig.Clone();
        var filter = BuildTacticalMarketFilter();
        var service = CreateTacticalService();

        var result = await tacticalBestXiLatestSearch.RunAsync(ct =>
        {
            var sw = Stopwatch.StartNew();
            var xi = service.FindBestXi(pool, configSnapshot, filter, 15, ct);
            sw.Stop();
            return new TacticalBestXiSearchResult(xi, sw.Elapsed.TotalMilliseconds);
        }, TimeSpan.Zero);

        if (result is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            tacticalBestXi = result.Xi;
            BindBestXiGrid(result.Xi);
            tacticalBestXiCard.IsVisible = true;
            RenderTacticalPitch();
            if (tacticalStatusLabel is not null)
            {
                tacticalStatusLabel.Text = Loc.F(
                    "Best XI: {0}/11 assigned · avg {1:0.0}% · {2:0.0} ms",
                    result.Xi.AssignedCount,
                    result.Xi.AverageFit,
                    result.ElapsedMs);
            }
        });
    }

    void BindBestXiGrid(BestXiResult xi)
    {
        if (tacticalBestXiGrid is null) return;
        var rows = new TacticalBestXiRow[xi.Assignments.Count];
        for (int i = 0; i < xi.Assignments.Count; i++)
        {
            var a = xi.Assignments[i];
            rows[i] = new TacticalBestXiRow(
                a.SlotNumber,
                a.SlotIndex,
                $"{PitchGrid.Get(a.IpCell).Code} → {PitchGrid.Get(a.OopCell).Code}",
                $"{AbbreviateRole(a.IpRoleCode)} / {AbbreviateRole(a.OopRoleCode)}",
                a.Fit?.Player,
                a.Fit?.TotalFit,
                a.Fit?.IpFit,
                a.Fit?.OopFit);
        }
        tacticalSuppressEvents = true;
        try
        {
            ToolGrid.SetItems(tacticalBestXiGrid, rows);
            if ((uint)tacticalSelectedSlotIndex < (uint)rows.Length)
                tacticalBestXiGrid.SelectedItem = rows[tacticalSelectedSlotIndex];
        }
        finally
        {
            tacticalSuppressEvents = false;
        }
        if (tacticalBestXiSummary is not null)
            tacticalBestXiSummary.Text = Loc.F("Best XI Average: {0:0.0}% ({1}/11)", xi.AverageFit, xi.AssignedCount);
    }

    static string AbbreviateRole(string roleId) => roleId switch
    {
        "Goalkeeper" => "GK",
        "BallPlayingGoalkeeper" => "BPG",
        "NoNonsenseGoalkeeper" => "NNG",
        "LineHoldingKeeper" => "LHK",
        "SweeperKeeper" => "SK",
        "CentreBack" => "CB",
        "BallPlayingCentreBack" => "BPD",
        "NoNonsenseCentreBack" => "NCB",
        "WideCentreBack" => "WCB",
        "AdvancedCentreBack" => "ACB",
        "OverlappingCentreBack" => "OCB",
        "CoveringCentreBack" => "CCB",
        "StoppingCentreBack" => "SCB",
        "CoveringWideCentreBack" => "CWCB",
        "StoppingWideCentreBack" => "SWCB",
        "FullBack" => "FB",
        "InsideFullBack" => "IFB",
        "HoldingFullBack" => "HFB",
        "PressingFullBack" => "PFB",
        "InsideWingBack" => "IWB",
        "PlaymakingWingBack" => "PWB",
        "WingBack" => "WB",
        "AdvancedWingBack" => "AWB",
        "HoldingWingBack" => "HWB",
        "PressingWingBack" => "PWB",
        "DefensiveMidfielder" => "DM",
        "BoxToBoxMidfielder" => "BBM",
        "BoxToBoxPlaymaker" => "BBP",
        "DeepLyingPlaymaker" => "DLP",
        "HalfBack" => "HB",
        "DroppingDefensiveMidfielder" => "DDM",
        "PressingDefensiveMidfielder" => "PDM",
        "ScreeningDefensiveMidfielder" => "SDM",
        "WideCoveringDefensiveMidfielder" => "WDM",
        "CentralMidfielder" => "CM",
        "MidfieldPlaymaker" => "MP",
        "WideCentralMidfielder" => "WCM",
        "PressingCentralMidfielder" => "PCM",
        "ScreeningCentralMidfielder" => "SCM",
        "WideCoveringCentralMidfielder" => "WCM",
        "ChannelMidfielder" => "CHM",
        "AdvancedPlaymaker" => "AP",
        "AttackingMidfielder" => "AM",
        "WideMidfielder" => "WM",
        "TrackingWideMidfielder" => "TWM",
        "WideOutletWideMidfielder" => "WOM",
        "InsideWinger" => "IW",
        "PlaymakingWinger" => "PW",
        "Winger" => "W",
        "InsideForward" => "IF",
        "WideForward" => "WF",
        "InsideOutletWinger" => "IOW",
        "WideOutletWinger" => "WOW",
        "TrackingWinger" => "TW",
        "FreeRole" => "FR",
        "SecondStriker" => "SS",
        "CentralOutletAttackingMidfielder" => "COAM",
        "SplittingOutletAttackingMidfielder" => "SOAM",
        "TrackingAttackingMidfielder" => "TAM",
        "CentreForward" => "CF",
        "ChannelForward" => "CHF",
        "DeepLyingForward" => "DLF",
        "FalseNine" => "F9",
        "Poacher" => "P",
        "TargetForward" => "TF",
        "CentralOutletCentreForward" => "COCF",
        "SplittingOutletCentreForward" => "SOCF",
        "TrackingCentreForward" => "TCF",
        _ => string.Concat(roleId.Where(char.IsUpper).DefaultIfEmpty('?')),
    };

    sealed record TacticalSlotSearchResult(TacticalCandidateRow[] Rows, double ElapsedMs, int Scanned, int SlotIndex, TacticalSlotConfig Slot);
    sealed record TacticalBestXiSearchResult(BestXiResult Xi, double ElapsedMs);
}
