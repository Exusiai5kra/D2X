using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class WindowAndBranchTests
{
    static string UiRoot([CallerFilePath] string source="")=>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,"../../winui"));

    [TestMethod]
    public void StandardWindowsCannotFakeTransparentCorners(){
        var root=UiRoot();
        foreach(var file in Directory.EnumerateFiles(root,"*.cs",SearchOption.AllDirectories)){
            var path=Path.GetRelativePath(root,file).Replace('\\','/');
            if(path.StartsWith("obj/") || path.StartsWith("bin/"))continue;
            string code=Regex.Replace(File.ReadAllText(file),@"\s+","");
            Assert.IsFalse(code.Contains("SetBorderAndTitleBar(false,false)"),path);
            if(path!="Services/WindowChrome.cs")Assert.IsFalse(code.Contains(".SetBorderAndTitleBar("),path);
            if(path!="Services/ToastWindow.cs")
                Assert.IsFalse(code.Contains("PanelBackdrop") && code.Contains("Colors.Transparent"),path);
        }
        foreach(var path in new[]{"App.xaml.cs","Views/OobeWindow.cs","Navigation/TrayMenuHost.cs","Controls/OutputWheel.cs"})
            StringAssert.Contains(File.ReadAllText(Path.Combine(root,path)),"WindowChrome.ApplyRoundedBorderless");
    }

    [TestMethod]
    [DataRow(80d,60d,false,.8,.15)]
    [DataRow(700d,240d,true,.75,.6)]
    [DataRow(-20d,480d,false,1d,1d)]
    public void OfferPositionSurvivesRebinding(double x,double y,bool right,double reach,double height){
        var position=BranchMath.NormalizeOffer(x,y,400,400);
        Assert.AreEqual(new BranchPosition(right,reach,height),position);
    }
}
