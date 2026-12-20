using System.Text;
using AxisCAD.IO.Native;

namespace AxisCAD.IO.Tests;

public sealed class AtomicFileWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AxisCAD.IO.Tests", Guid.NewGuid().ToString("N"));

    public AtomicFileWriterTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Creates_new_file()
    {
        var path = Path.Combine(_dir, "a.axcad");
        AtomicFileWriter.WriteAllBytes(path, "hello"u8);
        Assert.Equal("hello", File.ReadAllText(path, Encoding.UTF8));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Replaces_existing_file_and_keeps_backup()
    {
        var path = Path.Combine(_dir, "a.axcad");
        var backup = Path.Combine(_dir, "a.axcad.bak");
        File.WriteAllText(path, "v1");
        AtomicFileWriter.WriteAllBytes(path, "v2"u8, backup);
        Assert.Equal("v2", File.ReadAllText(path));
        Assert.Equal("v1", File.ReadAllText(backup));
    }

    [Fact]
    public void Failure_while_writing_leaves_original_untouched_and_no_temp_file()
    {
        var path = Path.Combine(_dir, "a.axcad");
        File.WriteAllText(path, "original");

        Assert.Throws<InvalidOperationException>(() => AtomicFileWriter.Write(path, s =>
        {
            s.Write("partial"u8);
            throw new InvalidOperationException("simulated failure");
        }));

        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Missing_directory_is_reported()
    {
        var path = Path.Combine(_dir, "missing", "a.axcad");
        Assert.Throws<DirectoryNotFoundException>(() => AtomicFileWriter.WriteAllBytes(path, "x"u8));
    }
}
