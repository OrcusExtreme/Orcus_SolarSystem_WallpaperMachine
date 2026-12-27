using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Jint.Runtime.Modules;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>화면의 실제 JS 모듈을 .NET 안에서 실행한다. 브라우저 기능(DOM, 캔버스)은 없다.</summary>
internal static class Js
{
    public static readonly string Root = Repo.PathOf("src", "ui", "js");

    private static readonly JsonSerializerOptions InputJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private const string Prelude = """
        import * as scale from './core/scale.js';
        import * as projection from './core/projection.js';
        import * as orbit from './core/orbit.js';
        import * as telemetry from './core/telemetry.js';
        import * as i18n from './core/i18n.js';
        import * as timezone from './core/timezone.js';
        import * as palette from './core/palette.js';
        import * as settingsModel from './core/settings-model.js';
        import * as format from './core/format.js';
        import * as hit from './core/hit.js';
        import * as desktop from './core/desktop.js';
        import * as ipc from './core/ipc.js';
        import * as model from './core/model.js';
        import * as panel from './core/panel-model.js';
        import * as camera from './core/camera.js';
        import * as sizes from './core/sizes.js';
        import * as hud from './core/hud.js';
        import * as surfaces from './core/surfaces.js';
        import * as noise from './core/noise.js';
        import * as shaders from './render/shaders.js';
        import * as textures from './render/textures.js';
        import * as caches from './render/caches.js';
        import * as controls from './view/controls.js';
        import * as timeControls from './view/time-controls.js';
        import * as dom from './view/dom.js';

        const digits = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
        const values = new Map([...digits].map((c, i) => [c, i]));
        function toBytes(text) {
          const clean = text.replace(/=+$/, ''), out = new Uint8Array(Math.floor(clean.length * 3 / 4));
          let bits = 0, count = 0, at = 0;
          for (let i = 0; i < clean.length; i++) {
            bits = (bits << 6) | values.get(clean[i]);
            count += 6;
            if (count >= 8) { count -= 8; out[at++] = (bits >> count) & 255; }
          }
          return out;
        }

        """;

    // 스레드마다 엔진 하나를 다시 쓴다. 매번 만들면 테스트 시간이 대부분 준비에 든다. 모듈이 기억하는 것은 화면의 말뿐이라 실행할 때마다 되돌린다.
    [ThreadStatic]
    private static Engine? _engine;

    private static int _runs;

    /// <param name="body">결과를 return하는 함수 본문. 입력은 <c>input</c>으로 받는다.</param>
    public static JsonNode Run(string body, object? input = null)
    {
        Engine engine = _engine ??= new Engine(o => o.EnableModules(new CachedLoader()).TimeoutInterval(TimeSpan.FromSeconds(30)));
        string name = $"test{Interlocked.Increment(ref _runs)}";
        engine.SetValue("inputJson", JsonSerializer.Serialize(input, InputJson));
        engine.Modules.Add(name, $"{Prelude}\nconst input = JSON.parse(inputJson);\nexport const result = JSON.stringify((() => {{\ni18n.setLocale('ko');\n{body}\n}})());");
        return JsonNode.Parse(engine.Modules.Import(name).Get("result").AsString())!;
    }

    public static double Number(string expression, object? input = null) => Run($"return {expression};", input).GetValue<double>();

    public static string Text(string expression, object? input = null) => Run($"return {expression};", input).GetValue<string>();
}

/// <summary>같은 파일을 테스트마다 다시 분석하지 않는다. 실행 상태는 엔진마다 새로 만든다.</summary>
internal sealed class CachedLoader : IModuleLoader
{
    private static readonly ConcurrentDictionary<string, Prepared<Acornima.Ast.Module>> Parsed = new();
    private readonly DefaultModuleLoader _files = new(Js.Root);

    public ResolvedSpecifier Resolve(string? referencingModuleLocation, ModuleRequest moduleRequest) => _files.Resolve(referencingModuleLocation, moduleRequest);

    public Module LoadModule(Engine engine, ResolvedSpecifier resolved) =>
        ModuleFactory.BuildSourceTextModule(engine, Parsed.GetOrAdd(resolved.Uri!.LocalPath, path => Engine.PrepareModule(File.ReadAllText(path), path)));
}
