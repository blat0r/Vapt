using Vapt.Core.Disk;

namespace Vapt.Core.Tests;

public class DiskNameTests
{
    [Fact]
    public void Names_come_back_identical()
    {
        string[] names = ["index.js", "ação com acento.txt", "日本語.txt", "emoji \uD83C\uDFAE.png", "solto \uD83D.bin", "outro \uDC00", "", new string('x', 400), new string('é', 400)];
        var dir = new DiskNode("C:\\", NodeKind.Directory, null);
        foreach (var name in names)
        {
            var file = new DiskNode(name, NodeKind.File, dir, 5);
            Assert.Equal(name, file.Name);
            Assert.Equal(Path.Combine("C:\\", name), file.FullPath);
        }
    }

    [Fact]
    public void Random_names_come_back_identical()
    {
        var rnd = new Random(7);
        for (var i = 0; i < 20000; i++)
        {
            var chars = new char[rnd.Next(1, 400)];
            for (var k = 0; k < chars.Length; k++)
            {
                chars[k] = (char)rnd.Next(32, 0xFFFF);
            }

            var name = new string(chars);
            Assert.Equal(name, new DiskNode(name, NodeKind.File, null).Name);
        }
    }

    [Fact]
    public void Date_and_counts_survive()
    {
        var dir = new DiskNode("C:\\", NodeKind.Directory, null);
        var when = new DateTime(2026, 11, 30, 14, 9, 52, DateTimeKind.Utc);
        var file = new DiskNode("a", NodeKind.File, dir, 10) { Modified = when };
        Assert.Equal(when, file.Modified);
        Assert.Equal(1, file.FileCount);
        Assert.Empty(file.Children);
        dir.Publish([file]);
        dir.AddUp(10, 1);
        Assert.Equal((10, 1), (dir.Size, dir.FileCount));
        dir.Remove(file);
        Assert.Equal((0, 0), (dir.Size, dir.FileCount));
        Assert.Equal(default, new DiskNode("v", NodeKind.File, null) { Modified = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc) }.Modified);
    }
}
