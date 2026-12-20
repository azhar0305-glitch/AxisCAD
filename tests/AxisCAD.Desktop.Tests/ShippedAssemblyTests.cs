using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AxisCAD.Desktop.Tests;

/// <summary>
/// D-040: the OpenGL libraries that SkiaSharp.Views.WPF depends on for SKGLElement (OpenTK, GLWpfControl, glfw) are left
/// out. Only SkiaSharp.Views.WPF may reference them, for the control AxisCAD does not use; anything else referencing
/// them would fail at run time.
/// D-036: the Windows SDK projection (Microsoft.Windows.SDK.NET.dll) is left out of the application because nothing
/// references it. This guards that: if AxisCAD or a package starts using WinRT APIs from it, the app would fail at run
/// time with a missing assembly, so the build must ship it again and the licence question must be revisited.
/// </summary>
public sealed class ShippedAssemblyTests
{
    private static readonly string[] Excluded = ["Microsoft.Windows.SDK.NET", "Microsoft.Windows.UI.Xaml"];

    [Fact]
    public void Application_output_does_not_contain_or_list_the_windows_sdk_projection()
    {
        var output = AppOutput();
        foreach (var name in Excluded)
        {
            Assert.False(File.Exists(Path.Combine(output, name + ".dll")), $"{name}.dll is in {output}");
        }

        var deps = File.ReadAllText(Path.Combine(output, "AxisCAD.deps.json"));
        Assert.DoesNotContain("Microsoft.Windows.SDK.NET.dll", deps, StringComparison.Ordinal);
        Assert.Contains("WinRT.Runtime.dll", deps, StringComparison.Ordinal); // still needed: SkiaSharp references it
    }

    [Fact]
    public void No_shipped_assembly_references_the_windows_sdk_projection()
    {
        var output = AppOutput();
        var checkedCount = 0;
        foreach (var file in Directory.EnumerateFiles(output, "*.dll"))
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) continue; // native libraries such as libSkiaSharp.dll
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) continue;
            checkedCount++;
            foreach (var handle in reader.AssemblyReferences)
            {
                var name = reader.GetString(reader.GetAssemblyReference(handle).Name);
                Assert.False(Excluded.Contains(name, StringComparer.Ordinal), $"{Path.GetFileName(file)} references {name}");
            }
        }

        Assert.True(checkedCount > 10, $"only {checkedCount} managed assemblies found in {output}");
    }

    [Fact]
    public void Application_output_does_not_contain_or_list_the_opengl_libraries()
    {
        var output = AppOutput();
        var files = Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(files, f => f!.StartsWith("OpenTK", StringComparison.OrdinalIgnoreCase)
            || f.StartsWith("GLWpfControl", StringComparison.OrdinalIgnoreCase) || f.Contains("glfw", StringComparison.OrdinalIgnoreCase));
        var deps = File.ReadAllText(Path.Combine(output, "AxisCAD.deps.json"));
        Assert.DoesNotContain("OpenTK", deps, StringComparison.Ordinal);
        Assert.Contains("SkiaSharp.Views.WPF.dll", deps, StringComparison.Ordinal); // the CPU control AxisCAD draws with stays
    }

    [Fact]
    public void Only_skiasharp_views_references_the_opengl_libraries()
    {
        foreach (var (file, reference) in References(AppOutput()))
        {
            var openGl = reference.StartsWith("OpenTK", StringComparison.Ordinal) || reference == "GLWpfControl";
            Assert.False(openGl && file != "SkiaSharp.Views.WPF.dll", $"{file} references {reference}");
        }
    }

    private static List<(string File, string Reference)> References(string output)
    {
        var result = new List<(string, string)>();
        foreach (var file in Directory.EnumerateFiles(output, "*.dll"))
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) continue;
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) continue;
            foreach (var handle in reader.AssemblyReferences)
            {
                result.Add((Path.GetFileName(file), reader.GetString(reader.GetAssemblyReference(handle).Name)));
            }
        }

        return result;
    }

    /// <summary>The desktop app's build output for the same configuration as this test run.</summary>
    /// <summary>
    /// Every third-party DLL next to AxisCAD.exe is named in THIRD_PARTY_NOTICES.md (by file name, or by its first two
    /// name parts for a family such as UglyToad.PdfPig.*), so a new dependency cannot ship without its notice.
    /// </summary>
    [Fact]
    public void Every_third_party_assembly_is_named_in_the_notices()
    {
        var output = AppOutput();
        var notices = File.ReadAllText(Path.Combine(output, "..", "..", "..", "..", "..", "THIRD_PARTY_NOTICES.md"));
        string[] platform = ["AxisCAD.", "System.", "Microsoft.", "WindowsBase", "Presentation", "netstandard", "mscorlib", "UIAutomation", "ReachFramework", "WindowsFormsIntegration", "DirectWriteForwarder"];
        var thirdParty = Directory.EnumerateFiles(output, "*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Where(n => !platform.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && !n.StartsWith("Accessibility", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(thirdParty);
        Assert.All(thirdParty, name =>
        {
            var family = string.Join('.', name.Split('.').Take(2));
            Assert.True(notices.Contains(name, StringComparison.Ordinal) || notices.Contains(family, StringComparison.Ordinal), $"{name}.dll is not in THIRD_PARTY_NOTICES.md");
        });
    }

    private static string AppOutput()
    {
        var testDir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = testDir.Name;                     // net10.0-windows10.0.19041.0
        var configuration = testDir.Parent!.Name;         // Debug or Release
        var root = testDir;
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AxisCAD.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var output = Path.Combine(root.FullName, "src", "AxisCAD.Desktop", "bin", configuration, framework);
        Assert.True(File.Exists(Path.Combine(output, "AxisCAD.dll")), $"desktop build output not found at {output}");
        return output;
    }
}
