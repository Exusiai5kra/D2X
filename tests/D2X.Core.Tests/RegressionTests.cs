using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class RegressionTests
{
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
