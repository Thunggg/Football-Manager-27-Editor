using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

public sealed class MoneyballTests : IDisposable
{
    readonly string langFile = Path.Combine(Path.GetTempPath(), "fm27-mb-lang-" + Guid.NewGuid().ToString("N") + ".txt");
    readonly string curFile = Path.Combine(Path.GetTempPath(), "fm27-mb-cur-" + Guid.NewGuid().ToString("N") + ".txt");

    public MoneyballTests()
    {
        LanguageSetting.SettingPathOverride = langFile;
        LanguageSetting.Set(AppLanguage.English);
        CurrencySetting.SettingPathOverride = curFile;
        CurrencySetting.Set(CurrencySetting.All[0]); // GBP
    }

    public void Dispose()
    {
        LanguageSetting.Set(AppLanguage.English);
        LanguageSetting.SettingPathOverride = Path.Combine(Path.GetTempPath(), "fm27-app-tests-lang-" + Environment.ProcessId + ".txt");
        CurrencySetting.Set(CurrencySetting.All[0]);
        CurrencySetting.SettingPathOverride = Path.Combine(Path.GetTempPath(), "fm27-app-tests-cur-" + Environment.ProcessId + ".txt");
        if (File.Exists(langFile)) File.Delete(langFile);
        if (File.Exists(curFile)) File.Delete(curFile);
    }

    static PlayerRecord MakePlayer(byte gkRating, int? wage = null, DateOnly? expires = null, string? club = "FC Test")
    {
        var pos = new byte[14];
        Array.Fill(pos, (byte)1);
        pos[(int)PlayerPosition.Goalkeeper] = gkRating;
        pos[(int)PlayerPosition.Striker] = gkRating >= 15 ? (byte)1 : (byte)20;

        ContractInfo? contract = wage is { } w
            ? new ContractInfo(0x5000, w, expires, null, club is null ? null : new ClubInfo(0x9000, club, club))
            : null;

        return new PlayerRecord
        {
            Address = 0x1000,
            VtableRva = 0x100,
            CommonName = "Sample Player",
            CurrentAbility = 145,
            PotentialAbility = 165,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            Height = 182,
            DateOfBirth = new DateOnly(2003, 6, 1),
            Contract = contract,
            RawAttributes = new byte[Enum.GetValues<PlayerAttribute>().Length],
            AttributeScale = 5,
            Positions = pos,
            Personality = new byte[Enum.GetValues<PersonalityAttribute>().Length],
        };
    }

    [Fact]
    public void Role_options_separate_goalkeepers_and_outfield_players()
    {
        var gk = MakePlayer(gkRating: 20);
        var gkOptions = MainWindow.BuildMoneyballRoleOptions(gk);
        Assert.Null(gkOptions[0].Role);
        Assert.All(gkOptions.Skip(1), opt => Assert.Equal(RoleGroup.Goalkeeper, opt.Role!.Group));

        var striker = MakePlayer(gkRating: 1);
        var stOptions = MainWindow.BuildMoneyballRoleOptions(striker);
        Assert.Null(stOptions[0].Role);
        Assert.All(stOptions.Skip(1), opt => Assert.NotEqual(RoleGroup.Goalkeeper, opt.Role!.Group));
    }

    [Fact]
    public void Mode_options_include_direct_replacement_and_playstyle_clone()
    {
        var modes = MainWindow.BuildMoneyballModeOptions();
        Assert.Equal(2, modes.Count);
        Assert.Equal(SimilarityMode.DirectReplacement, modes[0].Mode);
        Assert.Equal("Direct Replacement", modes[0].ToString());
        Assert.Equal(SimilarityMode.PlaystyleClone, modes[1].Mode);
        Assert.Equal("Playstyle Clone", modes[1].ToString());

        LanguageSetting.Set(AppLanguage.Vietnamese);
        Assert.Equal("Thay thế trực tiếp", modes[0].ToString());
        Assert.Equal("Bản sao / Wonderkid", modes[1].ToString());
    }

    [Fact]
    public void Moneyball_row_formats_similarity_wage_diff_and_free_agents()
    {
        var gameDate = new DateOnly(2026, 9, 14);
        var paid = MakePlayer(gkRating: 1, wage: 35_000, expires: new DateOnly(2028, 6, 30));
        var free = MakePlayer(gkRating: 1, wage: null, expires: null, club: null);

        var rowCheaper = new MainWindow.MoneyballRow(paid, 93.45, 98.21, -15_000, gameDate);
        Assert.Equal("93.5%", rowCheaper.MatchText);
        Assert.Equal("98.2%", rowCheaper.StyleText);
        Assert.Equal("23", rowCheaper.AgeText);
        Assert.Equal("145", rowCheaper.CaText);
        Assert.Equal("165", rowCheaper.PaText);
        Assert.Equal("£35,000", rowCheaper.WageText);
        Assert.Equal("-£15,000", rowCheaper.WageDiffText);
        Assert.Equal("—", MainWindow.MoneyballRow.FormatWageDiff(null));
        Assert.Equal("+£20,000", MainWindow.MoneyballRow.FormatWageDiff(20_000));

        var rowFree = new MainWindow.MoneyballRow(free, 88.0, 95.0, -50_000, gameDate);
        Assert.Equal("Free", rowFree.WageText);
        Assert.Equal("Free agent", rowFree.Club);
        Assert.Equal("Free agent", rowFree.ContractExpiresText);

        LanguageSetting.Set(AppLanguage.Vietnamese);
        Assert.Equal("Tìm bản sao (Moneyball)", Loc.S("Find Similar (Moneyball)"));
        Assert.Equal("% Hợp", Loc.S("Match %"));
        Assert.Equal("% Lối đá", Loc.S("Style %"));
        Assert.Equal("Tự do", rowFree.WageText);
        Assert.Equal("Cầu thủ tự do", rowFree.Club);
        Assert.Equal("Chênh lệch lương", Loc.S("Wage Diff"));
    }
}
