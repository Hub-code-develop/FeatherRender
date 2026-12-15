// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace FeatherRender.Native;

/// <summary>未实现 GL 命令的调用统计：每个名字第一次被调用时往 stderr 打一行，方便定位缺口。</summary>
public static class StubStats
{
    private static readonly Dictionary<string, int> s_counts = new();
    private static readonly List<(string Name, int Count)> s_report = new();

    public static void Record(string name)
    {
        lock (s_counts)
        {
            s_counts.TryGetValue(name, out int c);
            s_counts[name] = c + 1;
            if (c == 0) Console.Error.WriteLine($"[FeatherRender.GL] 尚未实现，调用被忽略：{name}");
        }
    }

    public static int TotalCalls(string name)
    {
        lock (s_counts) return s_counts.GetValueOrDefault(name);
    }

    public static int DistinctCount
    {
        get { lock (s_counts) return s_counts.Count; }
    }

    /// <summary>导出给 C / 测试：把所有 stub 调用统计写成 "glFoo=3\n" 文本，返回写入的字节数。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_stub_report")]
    public static unsafe int Report(byte* buffer, int capacity)
    {
        lock (s_counts)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in s_counts.OrderByDescending(k => k.Value)) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
            int n = Math.Min(bytes.Length, Math.Max(0, capacity));
            if (buffer != null) for (int i = 0; i < n; i++) buffer[i] = bytes[i];
            return bytes.Length;
        }
    }
}
