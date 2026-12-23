using Robust.Shared.Profiling;

namespace Content.Client._KS14.ClientBench;

/// <summary>
///     Adds up what the engine's profiler (<see cref="ProfManager"/>) wrote for each frame into one tree.
/// </summary>
public sealed class KsClientBenchProfile
{
    public sealed class Node
    {
        public readonly Dictionary<int, Node> Children = new();
        public long Count;
        public double Seconds;
        public long Alloc;

        /// <summary>
        ///     Sum of the plain numbers logged under this name, such as draw calls.
        /// </summary>
        public long Number;
    }

    public readonly Node Root = new();
    public int Frames;

    /// <summary>
    ///     Frames that were overwritten before they were read. The buffer is too small if there are any.
    /// </summary>
    public int LostFrames;

    private readonly Stack<Node> _stack = new();
    private long _nextIndex;

    public void Start(ProfManager profManager)
    {
        _nextIndex = profManager.Buffer.IndexWriteOffset;
    }

    /// <summary>
    ///     Reads the frames that finished since the last call.
    /// </summary>
    public void Read(ProfManager profManager)
    {
        ref readonly var buffer = ref profManager.Buffer;
        for (; _nextIndex < buffer.IndexWriteOffset; _nextIndex++)
        {
            var index = buffer.Index(_nextIndex);
            if (buffer.IndexWriteOffset - _nextIndex > buffer.IndexBuffer.Length
                || index.StartPos < buffer.LogWriteOffset - buffer.LogBuffer.Length)
            {
                LostFrames++;
                continue;
            }

            Frames++;

            // A group is only named where it ends, so read backwards.
            _stack.Clear();
            var node = Root;
            for (var i = index.EndPos - 1; i >= index.StartPos; i--)
            {
                ref readonly var log = ref buffer.Log(i);
                switch (log.Type)
                {
                    case ProfLogType.GroupEnd:
                        _stack.Push(node);
                        node = Add(node, log.GroupEnd.StringId, log.GroupEnd.Value);
                        break;
                    case ProfLogType.GroupStart:
                        _stack.TryPop(out var parent);
                        node = parent ?? Root;
                        break;
                    case ProfLogType.Value:
                        Add(node, log.Value.StringId, log.Value.Value);
                        break;
                }
            }
        }
    }

    private static Node Add(Node parent, int stringId, in ProfValue value)
    {
        if (!parent.Children.TryGetValue(stringId, out var node))
            parent.Children[stringId] = node = new Node();

        node.Count++;
        switch (value.Type)
        {
            case ProfValueType.TimeAllocSample:
                node.Seconds += value.TimeAllocSample.Time;
                node.Alloc += value.TimeAllocSample.Alloc;
                break;
            case ProfValueType.Int32:
                node.Number += value.Int32;
                break;
            case ProfValueType.Int64:
                node.Number += value.Int64;
                break;
        }

        return node;
    }
}
