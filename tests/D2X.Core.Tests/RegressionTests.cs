using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class RegressionTests
{
    [TestMethod]
    public void ReleaseAssetsMustBelongToTheCurrentRepository()
    {
        const string slug="Exusiai5kra/D2X";
        Assert.AreEqual("https://api.github.com/repos/"+slug+"/releases", Release.Api);
        var current=new BuildId(new Version(1,0,0));
        const string name="D2X-1.0.1-Setup.exe";
        const string url="https://github.com/"+slug+"/releases/download/v1.0.1/"+name;
        string Feed(string asset)=>System.Text.Json.JsonSerializer.Serialize(new {
            tag_name="v1.0.1",draft=false,prerelease=false,
            assets=new[]{new{name,size=123,digest="sha256:"+new string('a',64),browser_download_url=asset}}
        });
        Assert.AreEqual(url,Release.Parse(Feed(url),current)!.Url.AbsoluteUri);
        Assert.Throws<InvalidDataException>(()=>Release.Parse(Feed(url.Replace(slug,"other/D2X")),current));
    }

    [TestMethod]
    public void UpdateSelectsInstallerEvenIfPortableIsFirst()
    {
        const string root="https://github.com/Exusiai5kra/D2X/releases/download/v1.2.0/D2X-1.2.0-";
        var feed=System.Text.Json.JsonSerializer.Serialize(new {
            tag_name="v1.2.0", draft=false, prerelease=false,
            assets=new[]{"Portable.zip","Setup.exe"}.Select(suffix=>new {
                name="D2X-1.2.0-"+suffix, size=123, digest="sha256:"+new string('a',64),
                browser_download_url=root+suffix
            })
        });
        Assert.AreEqual(root+"Setup.exe",Release.Parse(feed,new BuildId(new Version(1,1,0)))!.Url.AbsoluteUri);
    }

    [TestMethod]
    public void SyntheticInputAndSettings()
    {
        // Hardware modes are never discovered or run by dotnet test.
        int result = Tests.Run("--test");
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "test-results.txt"));
        Assert.AreEqual(0, result, string.Join(Environment.NewLine, lines.TakeLast(10)));
        Assert.IsTrue(lines.Count(line => line.StartsWith("PASS ", StringComparison.Ordinal)) >= 269);
        Assert.AreEqual("PASS invalid map rejected", lines[^1]);
    }
}
