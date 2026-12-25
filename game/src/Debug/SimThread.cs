using System;
using System.Diagnostics;
using System.Threading;
using Godot;

namespace LeftBelow.Game.Debug;

/// <summary>
/// The simulation and the base stations run on a thread of their own while the pictures are drawn, so a map that takes a
/// tenth of a second to fit does not hold any picture up. Only one side touches the simulation at a time, no locks needed:
/// a piece of work starts when all nodes are done with a picture, and until it is finished the views keep what they show
/// (<see cref="Busy"/>). A key or click may give the simulation an order, so it waits for the piece to end first. The order
/// of steps is the same as without the thread: what a run gives does not depend on it.
/// </summary>
public partial class SimThread : Node
{
    private readonly AutoResetEvent _go = new(false);
    private readonly ManualResetEventSlim _idle = new(true);
    private Action? _due, _work;
    private volatile bool _quit;
    private volatile Exception? _failed;
    private double _took;

    public SimThread()
    {
        Name = "SimThread";
        ProcessPriority = int.MaxValue; // after every other node
        new Thread(Loop) { IsBackground = true, Name = "Simulation" }.Start();
    }

    /// <summary>It works: hands off the simulation and the base stations.</summary>
    public bool Busy => !_idle.IsSet;
    /// <summary>A piece of work waits for the end of this picture.</summary>
    public bool Waiting => _due is not null;

    /// <summary>To be run once this picture is done.</summary>
    public void Next(Action work) => _due = work;

    /// <summary>Waits until it is finished.</summary>
    public void Settle() => _idle.Wait();

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey or InputEventMouseButton) Settle();
    }

    public override void _Process(double delta)
    {
        if (_failed is { } x) { _failed = null; GD.PushError(x.ToString()); }
        // (what the nodes asked to be redrawn is drawn after this, and may still look at the simulation)
        if (_due is not null) CallDeferred(MethodName.Later);
    }

    private void Later() => CallDeferred(MethodName.Begin);

    private void Begin()
    {
        if (_due is null || Busy) return;
        Perf.Add("sim+base", _took);
        (_work, _due) = (_due, null);
        _idle.Reset();
        _go.Set();
    }

    private void Loop()
    {
        while (true)
        {
            _go.WaitOne();
            if (_quit) return;
            long begun = Stopwatch.GetTimestamp();
            try { _work!(); }
            catch (Exception e) { _failed = e; }
            _took = Stopwatch.GetElapsedTime(begun).TotalMilliseconds;
            _idle.Set();
        }
    }

    public override void _ExitTree()
    {
        _due = null;
        Settle();
        _quit = true;
        _go.Set();
    }
}
