using System.IO;

namespace T3Widget.Tests;

public class UpdaterTests
{
    private const string Good = "https://github.com/CarsonHill27/t3-widget/releases/download/v9.0.0/T3Widget.exe";

    private static Update? Parse(string url = Good, string digest = "\"sha256:abc\"", string tag = "v9.0.0") => Updater.Parse(
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"T3Widget.exe","browser_download_url":"{{url}}","digest":{{digest}}}]}""", new(1, 0, 0));

    [Fact] public void Finds_a_newer_release() => Assert.Equal(new Update(new(9, 0, 0), Good, "abc"), Parse());
    [Fact] public void Ignores_the_same_version() => Assert.Null(Parse(tag: "v1.0.0"));
    [Fact] public void Refuses_a_missing_checksum() => Assert.Null(Parse(digest: "null"));
    [Fact] public void Refuses_another_address() => Assert.Null(Parse(url: "https://github.com/someone/else/releases/download/v9.0.0/T3Widget.exe"));

    [Fact]
    public void Checks_the_download()
    {
        const string emptyFile = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        Assert.True(Updater.Matches([], emptyFile));
        Assert.False(Updater.Matches([1], emptyFile));
    }

    [Fact]
    public void Puts_the_old_exe_back_when_the_new_one_wont_start()
    {
        var dir = Directory.CreateTempSubdirectory("t3widget-test").FullName;
        try
        {
            var exe = Path.Combine(dir, "App.exe");
            File.WriteAllText(exe, "old");
            File.WriteAllText(exe + ".new", "not a program");
            Assert.False(Updater.Install(exe, exe + ".new", TimeSpan.FromSeconds(1)));
            Assert.Equal("old", File.ReadAllText(exe));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
