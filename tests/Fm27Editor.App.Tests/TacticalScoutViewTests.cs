using Avalonia.Controls;
using Avalonia.LogicalTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

public sealed class TacticalScoutViewTests : IDisposable
{
    readonly string langFile = Path.Combine(Path.GetTempPath(), "fm27-ts-lang-" + Guid.NewGuid().ToString("N") + ".txt");

    public TacticalScoutViewTests()
    {
        LanguageSetting.SettingPathOverride = langFile;
        LanguageSetting.Set(AppLanguage.English);
    }

    public void Dispose()
    {
        LanguageSetting.Set(AppLanguage.English);
        LanguageSetting.SettingPathOverride = Path.Combine(Path.GetTempPath(), "fm27-app-tests-lang-" + Environment.ProcessId + ".txt");
        if (File.Exists(langFile)) File.Delete(langFile);
    }

    [Fact]
    public void Tactical_scout_view_renders_24_pitch_cells_and_supports_bilingual_labels()
    {
        AvaloniaTestThread.Run(() =>
        {
            var app = new MainWindow();
            try
            {
                var method = typeof(MainWindow).GetMethod("BuildTacticalScoutView",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var view = Assert.IsAssignableFrom<Control>(method.Invoke(app, null));

                var grids = view.GetLogicalDescendants().OfType<DataGrid>().ToArray();
                Assert.Equal(2, grids.Length); // Best XI grid + Top 50 candidates grid

                var buttons = view.GetLogicalDescendants().OfType<Button>().ToArray();
                Assert.True(buttons.Length >= 24);
            }
            finally
            {
                app.Close();
            }
        });

        LanguageSetting.Set(AppLanguage.Vietnamese);
        Assert.Equal("Tuyển trạch Chiến thuật", Loc.S("Tactical Scout"));
        Assert.Equal("Tự xếp Best XI", Loc.S("Auto Pick Best XI"));
        Assert.Equal("Đồng bộ OOP theo IP", Loc.S("Sync OOP to IP"));
        Assert.Equal("Lấy TI từ Tactic đang dùng", Loc.S("Import Active Tactic TI"));
    }

    [Fact]
    public void Candidate_row_formats_percentages_and_trait_tooltip()
    {
        var raw = new byte[Enum.GetValues<PlayerAttribute>().Length];
        var pos = new byte[Enum.GetValues<PlayerPosition>().Length];
        var pers = new byte[Enum.GetValues<PersonalityAttribute>().Length];
        var player = new PlayerRecord
        {
            Address = 0x1000,
            VtableRva = 0x100,
            CommonName = "Declan Rice",
            CurrentAbility = 165,
            PotentialAbility = 175,
            HomeReputation = 7000,
            CurrentReputation = 7000,
            WorldReputation = 7000,
            Height = 185,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = pos,
            Personality = pers,
        };

        var fit = new TacticalFitResult(
            player,
            TotalFit: 87.4f,
            IpFit: 85.0f,
            OopFit: 90.0f,
            TraitDelta: 1.25f,
            HiddenDelta: 0.5f,
            TacticalFamiliarityPct: 92.3,
            MatchedGoodTraits: 1UL << 6, // Plays Short Simple Passes
            MatchedBadTraits: 0UL);

        var row = new MainWindow.TacticalCandidateRow(fit, new DateOnly(2026, 8, 1));
        Assert.Equal("87.4%", row.TotalText);
        Assert.Equal("85.0%", row.IpText);
        Assert.Equal("90.0%", row.OopText);
        Assert.Equal("92.3%", row.TacFamText);
        Assert.Contains("1+/0-", row.TraitRiskBadge);
        Assert.Contains("Plays Short Simple Passes", row.TraitRiskTooltip);
    }
}
