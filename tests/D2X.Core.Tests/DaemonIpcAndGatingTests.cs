using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class DaemonIpcAndGatingTests
{
    static Frame SampleFrame => new(128, 128, 128, 128, 0, 0, 0, 0, 0, 88, false, true, false);

    [TestMethod]
    public void GameBarMonitorLazyGatingMatchesActiveXboxOnly()
    {
        var connectedXbox = new Status("DualSense Edge", "XInput · 已连接", SampleFrame, Mode: OutputMode.XInput, Xbox: true);
        Assert.IsTrue(GameBarMonitor.ShouldMonitor(false, connectedXbox));

        // Paused, disconnected, or released always disable monitoring.
        Assert.IsFalse(GameBarMonitor.ShouldMonitor(true, connectedXbox));
        Assert.IsFalse(GameBarMonitor.ShouldMonitor(false, connectedXbox with { Raw = null }));
        Assert.IsFalse(GameBarMonitor.ShouldMonitor(false, connectedXbox with { Released = true }));

        // Direct, Keyboard, and non-Xbox Sony modes stay disabled.
        foreach (var mode in new[] { OutputMode.Direct, OutputMode.Keyboard, OutputMode.DS4, OutputMode.DS5, OutputMode.DSE })
        {
            Assert.IsFalse(GameBarMonitor.ShouldMonitor(false, connectedXbox with { Mode = mode, Xbox = false }),
                $"Expected false for mode={mode} Xbox=false");
        }

        // Managed Xbox fallback (e.g. DS4/DS5 profile falling back to Xbox) still enables monitoring.
        Assert.IsTrue(GameBarMonitor.ShouldMonitor(false, connectedXbox with { Mode = OutputMode.DS4, Xbox = true }));
    }

    [TestMethod]
    public async Task IpcProtocolFramesAndPayloadsRoundTrip()
    {
        Assert.AreEqual($"D2X.IPC.{Environment.ProcessId}", IpcProtocol.PipeName(Environment.ProcessId));

        using var ms = new MemoryStream();
        var status = new Status("DualSense Edge", "XInput · 已连接", SampleFrame,
            new Output(0x1000, 10, 20, 100, -200, 300, -400, 5, -3, 17),
            1000, true, "竞速", "", OutputMode.XInput, true, false)
        {
            Released = false,
            HideFailure = "",
            OverlayInput = true,
            AdminMode = OutputMode.DSE,
            PanelInput = true,
            DirectAxes = new AxisSample(1, 2, 3, 4, 5, 6),
            Haptics = BluetoothFeedback.Fallback,
            DirectButtons = 0x2a
        };

        byte[] statusBytes = IpcProtocol.EncodeStatusUpdate(
            status, 3, [1, 4, 9], true, "已保存", "", "conflict", "audio", @"D:\Games\G.exe",
            false, true, 1, true);
        IpcProtocol.WriteFrame(ms, IpcProtocol.Kind.StatusUpdate, statusBytes);
        IpcProtocol.WriteFrame(ms, IpcProtocol.Kind.PadCommand, IpcProtocol.EncodePadCommand(7, 987654321L));
        IpcProtocol.WriteFrame(ms, IpcProtocol.Kind.ChordCaptured, IpcProtocol.EncodeInt32(0x104));
        IpcProtocol.WriteFrame(ms, IpcProtocol.Kind.UiAction, IpcProtocol.EncodeUiAction(IpcProtocol.UiActionKind.SchemeFeedback, -2, true));
        IpcProtocol.WriteFrame(ms, IpcProtocol.Kind.UiHidden, ReadOnlySpan<byte>.Empty);
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.Command, new DaemonCommand("SetMode", Index: 1, Mode: OutputMode.DS4));
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.RpcCall, new IpcRpcCall("req-1", "ChangeShortcut", Slot: 0, Shortcut: new Shortcut(3, 123)));
        var layoutId = Guid.NewGuid();
        var boundShortcuts = new bool[Shortcut.Count];
        boundShortcuts[Shortcut.Pause] = true;
        var snap = new DaemonSnapshot(1234, "1.0.0", false, true, true, new Settings(), 0, false, false, false,
            new GeneralOptions { PadBindings = Shortcut.Defaults() }, new Appearance(), false, TriggerPair.Default,
            new UpdateOptions(), false, "尚未检查", null, null, false, "已保存", "", "", "", "", "", false,
            boundShortcuts, new System.Collections.Generic.Dictionary<Guid, OutputMode> { [layoutId] = OutputMode.DS4 });
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.Snapshot, snap);
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.RpcReply, new IpcRpcReply("req-1", true, Message: "ok", Flag: true, Dropped: 42, BoundShortcuts: boundShortcuts));

        ms.Position = 0;

        var f1 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.IsNotNull(f1);
        Assert.AreEqual(IpcProtocol.Kind.StatusUpdate, f1.Value.Kind);
        var decoded = IpcProtocol.DecodeStatusUpdate(f1.Value.Payload);
        Assert.AreEqual("DualSense Edge", decoded.Status.Model);
        Assert.AreEqual(SampleFrame, decoded.Status.Raw);
        Assert.AreEqual((ushort)0x1000, decoded.Status.Mapped.Buttons);
        Assert.AreEqual(OutputMode.DSE, decoded.Status.AdminMode);
        Assert.AreEqual(new AxisSample(1, 2, 3, 4, 5, 6), decoded.Status.DirectAxes);
        Assert.AreEqual(0x2a, decoded.Status.DirectButtons);
        Assert.AreEqual(BluetoothFeedback.Fallback,decoded.Status.Haptics);
        Assert.AreEqual((byte)17,decoded.Status.Mapped.MouseButtons);
        Assert.AreEqual((byte)0,IpcProtocol.DecodeStatusUpdate(statusBytes[..^1]).Status.Mapped.MouseButtons);
        Assert.AreEqual(BluetoothFeedback.Idle,IpcProtocol.DecodeStatusUpdate(statusBytes[..^2]).Status.Haptics);
        Assert.AreEqual(3, decoded.Presses);
        CollectionAssert.AreEqual(new[] { 1, 4, 9 }, decoded.Order);
        Assert.IsTrue(decoded.GameBarFocused);
        Assert.AreEqual("已保存", decoded.SaveStatus);
        Assert.AreEqual(@"D:\Games\G.exe", decoded.FullscreenPath);
        Assert.IsTrue(decoded.Manage);
        Assert.AreEqual(1, decoded.ActiveIndex);
        Assert.IsTrue(decoded.Manual);

        var f2 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.PadCommand, f2!.Value.Kind);
        Assert.AreEqual((7, 987654321L), IpcProtocol.DecodePadCommand(f2.Value.Payload));

        var f3 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.ChordCaptured, f3!.Value.Kind);
        Assert.AreEqual(0x104, IpcProtocol.DecodeInt32(f3.Value.Payload));

        var f4 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.UiAction, f4!.Value.Kind);
        Assert.AreEqual((IpcProtocol.UiActionKind.SchemeFeedback, -2, true), IpcProtocol.DecodeUiAction(f4.Value.Payload));

        var f5 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.UiHidden, f5!.Value.Kind);
        Assert.AreEqual(0, f5.Value.Payload.Length);

        var f6 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.Command, f6!.Value.Kind);
        var cmd = System.Text.Json.JsonSerializer.Deserialize<DaemonCommand>(f6.Value.Payload, IpcProtocol.Json);
        Assert.AreEqual("SetMode", cmd!.Kind);
        Assert.AreEqual(1, cmd.Index);
        Assert.AreEqual(OutputMode.DS4, cmd.Mode);

        var f7 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.RpcCall, f7!.Value.Kind);
        var rpcCall = System.Text.Json.JsonSerializer.Deserialize<IpcRpcCall>(f7.Value.Payload, IpcProtocol.Json);
        Assert.AreEqual("req-1", rpcCall!.RequestId);
        Assert.AreEqual(new Shortcut(3, 123), rpcCall.Shortcut);

        var f8 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.Snapshot, f8!.Value.Kind);
        var snapDecoded = System.Text.Json.JsonSerializer.Deserialize<DaemonSnapshot>(f8.Value.Payload, IpcProtocol.Json);
        Assert.IsTrue(snapDecoded!.BoundShortcuts![Shortcut.Pause]);
        Assert.IsFalse(snapDecoded.BoundShortcuts[Shortcut.Mini]);
        Assert.AreEqual(OutputMode.DS4, snapDecoded.RememberedModes![layoutId]);

        var f9 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.RpcReply, f9!.Value.Kind);
        var rpcReply = System.Text.Json.JsonSerializer.Deserialize<IpcRpcReply>(f9.Value.Payload, IpcProtocol.Json);
        Assert.IsTrue(rpcReply!.Ok);
        Assert.AreEqual(42L, rpcReply.Dropped);
        Assert.IsTrue(rpcReply.BoundShortcuts![Shortcut.Pause]);

        // Clean EOF returns null.
        Assert.IsNull(await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None));
    }

    [TestMethod]
    public async Task IpcProtocolRejectsInvalidFrameLengthsAndMismatchedPipePeers()
    {
        foreach (int badLen in new[] { 0, -1, IpcProtocol.MaxFrameBytes + 1 })
        {
            byte[] header = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, badLen);
            using var badStream = new MemoryStream(header);
            await Assert.ThrowsExactlyAsync<InvalidDataException>(() => IpcProtocol.ReadFrameAsync(badStream, CancellationToken.None));
        }

        string pipeName = "D2X.Test." + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = server.WaitForConnectionAsync();
        await client.ConnectAsync(2000);
        await accept;

        Assert.IsFalse(IpcProtocol.VerifyClient(server, "DefinitelyWrongClient.exe"));
        Assert.IsFalse(IpcProtocol.VerifyServer(client, Environment.ProcessId + 99999));
    }

    [TestMethod]
    public void InputEventsClearResetTrimsCapacityAndPreservesHotPath()
    {
        var events = new InputEvents();
        var idle = SampleFrame;
        var pressed = idle with { Bits = 2 };
        var mapped = new Output(0x1000, 0, 0, 0, 0, 0, 0);

        for (int i = 0; i < InputEvents.ArchiveLimit + 100; i++)
        {
            events.Record(new(i % 2 == 0 ? idle : pressed, OutputMode.XInput, i % 2 == 0 ? default : mapped), 100 + i);
        }
        events.Drain();

        Assert.AreEqual(InputEvents.Limit, events.Entries.Count);
        var (rows, dropped) = events.Snapshot();
        Assert.AreEqual(InputEvents.ArchiveLimit, rows.Length);
        Assert.IsTrue(dropped > 0);
        int capacityBefore = events.Entries.Capacity;
        Assert.IsTrue(capacityBefore >= InputEvents.Limit);

        events.Clear(reset: true);
        Assert.AreEqual(0, events.Entries.Count);
        Assert.AreEqual(0, events.Entries.Capacity);
        var (afterRows, afterDropped) = events.Snapshot();
        Assert.AreEqual(0, afterRows.Length);
        Assert.AreEqual(0L, afterDropped);

        // Recording after reset re-emits the connection header cleanly.
        events.Record(new(pressed, OutputMode.XInput, mapped), 20000);
        var (restartedRows, _) = events.Snapshot();
        Assert.AreEqual("USB", restartedRows[0].Raw);
    }
}
