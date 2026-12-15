using System.Text.Json;

namespace DaylightCommander.Services.Interop;

/// <summary>공용 등록 파일에 적힌 Daylight 앱 하나.</summary>
/// <param name="Id">저장소 이름에서 <c>-flutter</c>·<c>-avalonia</c>를 뺀 식별자 (예: <c>dove-zip</c>).</param>
/// <param name="Exe">실행 파일 경로.</param>
/// <param name="Capabilities">명령줄로 맡길 수 있는 일 (예: <c>compress</c>, <c>extract</c>, <c>terminal</c>).</param>
public sealed record RegisteredApp(string Id, string Name, string Exe, IReadOnlySet<string> Capabilities)
{
    public bool Can(string capability) => Capabilities.Contains(capability);
}

/// <summary>
/// Daylight 앱끼리 서로를 찾는 가장 가벼운 방법 — 공용 등록 파일(<c>apps.json</c>). 앱은 실행할 때 자기 이름·실행 파일 경로·능력을
/// 적고, 다른 앱은 이 파일을 읽어 필요한 앱의 실행 파일을 명령줄로 부른다. 규약은 application-release-templates의
/// <c>conventions/interop.md</c>이고 Flutter 앱의 <c>lib/interop/app_registry.dart</c>와 같은 파일 형식을 쓴다.
/// 읽고 쓰기는 <see cref="JsonDocument"/>/<see cref="Utf8JsonWriter"/>로 해서 NativeAOT에서도 리플렉션이 필요 없다.
/// </summary>
public sealed class AppRegistry(string? file = null)
{
    public string File { get; } = file ?? DefaultFile();

    /// <summary>Windows <c>%APPDATA%\Daylight\apps.json</c>, macOS <c>~/Library/Application Support/Daylight/apps.json</c>,
    /// Linux <c>$XDG_CONFIG_HOME/daylight/apps.json</c>(없으면 <c>~/.config</c>).</summary>
    public static string DefaultFile()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA");
            return Path.Combine(string.IsNullOrEmpty(appData) ? Path.Combine(home, "AppData", "Roaming") : appData, "Daylight", "apps.json");
        }
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Application Support", "Daylight", "apps.json");
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(home, ".config") : xdg, "daylight", "apps.json");
    }

    /// <summary>[id] 앱이 등록돼 있고 실행 파일이 아직 있으며 [capability]를 하면 돌려준다. 지워진 앱이 남긴 항목은 없는 것으로 본다.</summary>
    public RegisteredApp? Find(string id, string? capability = null)
    {
        try
        {
            using var doc = Read();
            if (doc is null || !doc.RootElement.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Object) return null;
            if (!apps.TryGetProperty(id, out var entry) || entry.ValueKind != JsonValueKind.Object) return null;
            if (!entry.TryGetProperty("exe", out var exeElement) || exeElement.ValueKind != JsonValueKind.String) return null;
            var exe = exeElement.GetString();
            if (string.IsNullOrEmpty(exe) || !System.IO.File.Exists(exe)) return null;
            var capabilities = new HashSet<string>(StringComparer.Ordinal);
            if (entry.TryGetProperty("capabilities", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } c) capabilities.Add(c);
            if (capability is not null && !capabilities.Contains(capability)) return null;
            var name = entry.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? id : id;
            return new RegisteredApp(id, name, exe, capabilities);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null; // 없거나 깨진 등록 파일은 등록된 앱이 없는 것으로 본다
        }
    }

    /// <summary>[app]을 적는다. 다른 앱의 항목은 그대로 둔다. 실패해도 예외를 내지 않는다 (등록은 덤이다).</summary>
    public void Register(RegisteredApp app)
    {
        try
        {
            using var existing = Read();
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            // 쓰는 도중 다른 앱이 읽다가 깨진 파일을 보지 않도록 새 파일을 만든 뒤 바꾼다.
            var temp = $"{File}.{Environment.ProcessId}.tmp";
            using (var stream = System.IO.File.Create(temp))
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("version", 1);
                w.WriteStartObject("apps");
                if (existing is not null && existing.RootElement.TryGetProperty("apps", out var apps) && apps.ValueKind == JsonValueKind.Object)
                    foreach (var other in apps.EnumerateObject())
                        if (other.Name != app.Id) other.WriteTo(w);
                w.WriteStartObject(app.Id);
                w.WriteString("name", app.Name);
                w.WriteString("exe", app.Exe);
                w.WriteStartArray("capabilities");
                foreach (var c in app.Capabilities.Order(StringComparer.Ordinal)) w.WriteStringValue(c);
                w.WriteEndArray();
                w.WriteString("updatedAt", DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff"));
                w.WriteEndObject();
                w.WriteEndObject();
                w.WriteEndObject();
            }
            System.IO.File.Move(temp, File, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    JsonDocument? Read()
    {
        try { return System.IO.File.Exists(File) ? JsonDocument.Parse(System.IO.File.ReadAllBytes(File)) : null; }
        catch (JsonException) { return null; }
    }
}
