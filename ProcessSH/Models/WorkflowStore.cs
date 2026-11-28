using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProcessSH.Models;

/// <summary>
/// 一个工作流 = 一组多行脚本，输入短名字即可整体执行（对齐 RunProcess 的 workflows）。
/// </summary>
public sealed class Workflow
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("commands")]
    public string Commands { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    public override string ToString() => Name;
}

/// <summary>
/// 工作流存储。文件：%LOCALAPPDATA%\ProcessSH\workflows.json
/// <para>格式：</para>
/// <code>
/// {
///   "Workflows": [
///     { "name": "deploy", "description": "构建并部署", "commands": "npm run build\nnpm run deploy" }
///   ]
/// }
/// </code>
/// macOS 版用 YAML（workflows.yml），Windows 版保持与其它配置一致的 JSON，免引入 YAML 依赖。
/// </summary>
public sealed class WorkflowStore
{
    private static readonly string AppDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProcessSH");

    private static readonly string FilePath = Path.Combine(AppDir, "workflows.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class WorkflowFile
    {
        [JsonPropertyName("Workflows")]
        public List<Workflow> Workflows { get; set; } = new();
    }

    private static WorkflowStore? _shared;
    private static readonly object _instanceLock = new();

    public static WorkflowStore Shared
    {
        get
        {
            lock (_instanceLock)
            {
                _shared ??= new WorkflowStore();
                return _shared;
            }
        }
    }

    private readonly List<Workflow> _workflows = new();
    private readonly object _listLock = new();

    private WorkflowStore() => Load();

    public IReadOnlyList<Workflow> Workflows
    {
        get { lock (_listLock) return _workflows.ToList(); }
    }

    public void Reload() => Load();

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;

            var json = File.ReadAllText(FilePath);
            var file = JsonSerializer.Deserialize<WorkflowFile>(json, JsonOptions);
            if (file?.Workflows == null) return;

            lock (_listLock)
            {
                _workflows.Clear();
                foreach (var w in file.Workflows)
                {
                    if (!string.IsNullOrWhiteSpace(w.Name))
                        _workflows.Add(w);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkflowStore] Load 失败: {ex.Message}");
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            WorkflowFile file;
            lock (_listLock) file = new WorkflowFile { Workflows = _workflows.ToList() };

            var json = JsonSerializer.Serialize(file, JsonOptions);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WorkflowStore] Save 失败: {ex.Message}");
        }
    }

    public void Add(Workflow workflow)
    {
        if (string.IsNullOrWhiteSpace(workflow.Name)) return;

        lock (_listLock)
        {
            var index = _workflows.FindIndex(w =>
                string.Equals(w.Name, workflow.Name, StringComparison.OrdinalIgnoreCase));

            if (index >= 0) _workflows[index] = workflow;
            else _workflows.Add(workflow);
        }

        Save();
    }

    public void Remove(string name)
    {
        lock (_listLock)
        {
            _workflows.RemoveAll(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        Save();
    }

    public void ReplaceAll(IEnumerable<Workflow> workflows)
    {
        lock (_listLock)
        {
            _workflows.Clear();
            _workflows.AddRange(workflows.Where(w => !string.IsNullOrWhiteSpace(w.Name)));
        }
        Save();
    }

    public Workflow? Get(string name)
    {
        lock (_listLock)
        {
            return _workflows.FirstOrDefault(w =>
                string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>补全用：按前缀匹配工作流名。</summary>
    public List<Workflow> Match(string prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return new List<Workflow>();

        lock (_listLock)
        {
            return _workflows
                .Where(w => w.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    /// 首词命中工作流名时，把整条命令替换成工作流脚本。
    /// 与别名不同，工作流不接受尾部参数（多行脚本里没有 $args 的位置）。
    /// </summary>
    public string Expand(string command)
    {
        var parts = command.Split(' ', 2, StringSplitOptions.None);
        if (parts.Length == 0) return command;

        var workflow = Get(parts[0]);
        return workflow == null || string.IsNullOrWhiteSpace(workflow.Commands)
            ? command
            : workflow.Commands;
    }
}
