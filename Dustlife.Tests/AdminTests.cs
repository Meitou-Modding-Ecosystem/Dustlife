using Meitou.Simulation;

namespace Dustlife.Tests;

/// <summary>The admin command: who may, and what the console sends.</summary>
[Collection("api")]
public sealed class AdminTests
{
    [Fact]
    public void OnlyListedIdentitiesAreAdmins()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["key_abc # host"]);
            Assert.True(PzaAdmin.Listed(path, "key_abc"));
            Assert.False(PzaAdmin.Listed(path, "key_abcd"));
        }
        finally { File.Delete(path); }
        Assert.False(PzaAdmin.Listed(path, "key_abc"));
    }

    [Fact]
    public void HelpAndStatusStayHereTheRestGoesToTheWorld()
    {
        var sent = new List<SimCommand>();
        string Run(params string[] words) => PzaAdmin.Console(new(words, 3, sent.Add, []), DustlifeSystem.AdminSubcommands, "HELP", () => "STATUS");
        Assert.Equal("HELP", Run());
        Assert.Equal("STATUS", Run("status"));
        Assert.Empty(sent);
        Run("siege", "The", "Hub");
        Assert.Equal("siege The Hub", Assert.IsType<PzaAdminCommand>(Assert.Single(sent)).Args);
    }
}
