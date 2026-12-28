using System.Windows.Media;

namespace T3Widget;

/// <summary>One set of colours, including the dog that comes with it.</summary>
public sealed record Theme(string Name, Color Surface, Color Raised, Color Track, Color Ink, Color Soft,
    Color GaugeFrom, Color GaugeTo, Color Working, Color Done, Color Bad, Color Warn,
    Breed Dog, Color Fur, Color Ears, Color White, Color Eye)
{
    // The "needs you" block is the same in every theme, so it always means the same thing.
    public static readonly Color Alert = C("#F7BC45"), AlertInk = C("#2B1D00");
    public static readonly Color Pink = C("#F59AAE"), Screen = C("#66719A"), ScreenLogo = C("#D5DCF2");
    public static readonly Color Tan = C("#C77F45"), Nose = C("#2A2028"), Bone = C("#FFE6A8");

    public static readonly IReadOnlyList<Theme> All =
    [
        new("Midnight", C("#1C1F2E"), C("#282C40"), C("#30354B"), C("#ECEEF8"), C("#A0A7C2"),
            C("#7F8CF5"), C("#C79BF7"), C("#6CC3F7"), C("#5AD6A0"), C("#FA7F70"), C("#F7BC45"),
            Breed.Shiba, C("#E9964E"), C("#C9762F"), C("#FFF1DD"), C("#2A2333")),
        new("Blossom", C("#2E1D2B"), C("#40293B"), C("#4D3447"), C("#FCEDF5"), C("#CFA6BF"),
            C("#F27FB0"), C("#FFC3A6"), C("#A9C6FF"), C("#8EDCB2"), C("#FF8078"), C("#F7BC45"),
            Breed.Samoyed, C("#F6EEF0"), C("#DCCAD3"), C("#FFFFFF"), C("#3B2A3A")),
        new("Matcha", C("#1B2A24"), C("#263A32"), C("#31493F"), C("#EDF5EC"), C("#A1BBAC"),
            C("#74BD84"), C("#DCE58A"), C("#82CDEB"), C("#9BE08A"), C("#FA8A74"), C("#F7BC45"),
            Breed.Beagle, C("#D99A5B"), C("#8F5630"), C("#FBF4E8"), C("#2B1F1A")),
        new("Charcoal", C("#17181C"), C("#25272D"), C("#2F3139"), C("#EFF0F3"), C("#A2A6B1"),
            C("#3FA7D6"), C("#7FE0D0"), C("#6CC3F7"), C("#5AD6A0"), C("#FA7F70"), C("#F7BC45"),
            Breed.Bernese, C("#50536B"), C("#3A3C50"), C("#FFFFFF"), C("#F2C479")),
    ];

    public static Theme Named(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
