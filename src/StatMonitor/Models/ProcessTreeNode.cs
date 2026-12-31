using System.Collections.ObjectModel;

namespace StatMonitor.Models;

/// <summary>
/// A presentation node for the parent/child process hierarchy.
/// </summary>
public sealed class ProcessTreeNode
{
    public ProcessTreeNode(ProcessSnapshot process)
    {
        Process = process ?? throw new ArgumentNullException(nameof(process));
    }

    public ProcessSnapshot Process { get; }
    public int Id => Process.Id;
    public string Name => Process.Name;
    public int ParentProcessId => Process.ParentProcessId;
    public double CpuPercent => Process.CpuPercent;
    public long MemoryBytes => Process.MemoryBytes;
    public string ProcessKind => Process.ProcessKind;
    public ObservableCollection<ProcessTreeNode> Children { get; } = new();
}
