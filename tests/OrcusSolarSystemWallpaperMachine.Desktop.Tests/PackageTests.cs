using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

/// <summary>
/// 배포본은 데스크톱 런타임에서 쓰지 않는 파일을 뺀다(<c>Directory.Build.targets</c>). 시험과 개발용 실행 파일은 PC에 있는 온전한 런타임을 쓰므로,
/// 필요한 파일을 빼도 여기서 살피지 않으면 배포본에서만 죽는다.
/// </summary>
public class PackageTests
{
    /// <summary>UIAutomationClient가 정적으로 참조하지 않고 이름으로 불러온다.</summary>
    private const string LoadedByName = "UIAutomationClientSideProviders";

    private static readonly Dictionary<string, string> Available = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .GroupBy(p => Path.GetFileNameWithoutExtension(p)!, StringComparer.OrdinalIgnoreCase) // 실행 파일이 .dll과 .exe로 함께 나오기도 한다
        .ToDictionary(g => g.Key, g => g.OrderBy(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First(), StringComparer.OrdinalIgnoreCase);

    private static T Read<T>(string name, Func<MetadataReader, T> read)
    {
        using var pe = new PEReader(File.OpenRead(Available[name]));
        return read(pe.GetMetadataReader());
    }

    private static string[] References(string name) => Read(name, md => md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)).ToArray());

    /// <summary>P/Invoke로 부르는 네이티브 파일의 이름(확장자 없이).</summary>
    private static string[] NativeCalls(string name) => Read(name, md => Enumerable.Range(1, md.GetTableRowCount(TableIndex.ModuleRef))
        .Select(row => Path.GetFileNameWithoutExtension(md.GetString(md.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name))).ToArray());

    [Fact]
    public void Nothing_the_app_needs_is_left_out_of_the_package()
    {
        var left = new Regex(XDocument.Load(Repo.PathOf("Directory.Build.targets")).Descendants("WpfFiles").Single().Value);
        string[] roots = [.. Available.Keys.Where(n => n.StartsWith("OrcusSolarSystemWallpaperMachine", StringComparison.Ordinal) && !n.EndsWith(".Tests", StringComparison.Ordinal)), LoadedByName];
        Assert.Contains("OrcusSolarSystemWallpaperMachine.App", roots);
        Assert.Contains("OrcusSolarSystemWallpaperMachine.Guardian", roots);

        var seen = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(roots);
        var missing = new List<string>();
        while (queue.TryDequeue(out string? name))
        {
            missing.AddRange(NativeCalls(name).Where(n => left.IsMatch(n)).Select(n => $"{name} → {n}(네이티브)"));
            foreach (string reference in References(name))
            {
                if (left.IsMatch(reference))
                    missing.Add($"{name} → {reference}");
                else if (Available.ContainsKey(reference) && seen.Add(reference)) // 런타임에 원래 없는 것은 옛 이름을 이어 주는 파일의 참조다
                    queue.Enqueue(reference);
            }
        }

        Assert.Empty(missing);
        Assert.All(["UIAutomationClient", "UIAutomationTypes", "WindowsBase", "PresentationCore", "DirectWriteForwarder"], name => Assert.Contains(name, seen)); // 정말 따라갔는지
    }

    [Fact]
    public void Unused_wpf_is_still_left_out()
    {
        var left = new Regex(XDocument.Load(Repo.PathOf("Directory.Build.targets")).Descendants("WpfFiles").Single().Value);

        Assert.All(["PresentationFramework", "PresentationFramework.Aero2", "ReachFramework"], name => Assert.Matches(left, name));
        // 네이티브 파일끼리의 의존은 위의 시험이 따라가지 않으므로 이름으로 확인한다.
        Assert.All(["PresentationNative_cor3", "wpfgfx_cor3", "D3DCompiler_47_cor3", "PenImc_cor3", "vcruntime140_cor3"], name => Assert.DoesNotMatch(left, name));
    }
}
