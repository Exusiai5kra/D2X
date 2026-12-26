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
        var cmd = IpcProtocol.ReadJson<DaemonCommand>(f6.Value.Payload);
        Assert.AreEqual("SetMode", cmd!.Kind);
        Assert.AreEqual(1, cmd.Index);
        Assert.AreEqual(OutputMode.DS4, cmd.Mode);

        var f7 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.RpcCall, f7!.Value.Kind);
        var rpcCall = IpcProtocol.ReadJson<IpcRpcCall>(f7.Value.Payload);
        Assert.AreEqual("req-1", rpcCall!.RequestId);
        Assert.AreEqual(new Shortcut(3, 123), rpcCall.Shortcut);

        var f8 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.Snapshot, f8!.Value.Kind);
        var snapDecoded = IpcProtocol.ReadJson<DaemonSnapshot>(f8.Value.Payload);
        Assert.IsTrue(snapDecoded!.BoundShortcuts![Shortcut.Pause]);
        Assert.IsFalse(snapDecoded.BoundShortcuts[Shortcut.Mini]);
        Assert.AreEqual(OutputMode.DS4, snapDecoded.RememberedModes![layoutId]);

        var f9 = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        Assert.AreEqual(IpcProtocol.Kind.RpcReply, f9!.Value.Kind);
        var rpcReply = IpcProtocol.ReadJson<IpcRpcReply>(f9.Value.Payload);
        Assert.IsTrue(rpcReply!.Ok);
        Assert.AreEqual(42L, rpcReply.Dropped);
        Assert.IsTrue(rpcReply.BoundShortcuts![Shortcut.Pause]);

        // Clean EOF returns null.
        Assert.IsNull(await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None));
    }

    [TestMethod]
    public async Task SourceGenIpcContextRoundTripsAllNestedTypesAndRelaxedEscaping()
    {
        var layoutId = Guid.NewGuid();
        var profile = new Profile
        {
            Name = "测试<A&B>+方案",
            Exe = @"C:\Games\Test\Game.exe",
            AdditionalApps = [@"C:\Games\Test\Launcher.exe"],
            LayoutId = layoutId,
            Mode = OutputMode.DSE,
            TriggerEffects = new TriggerPair(true, new TriggerSetting(TriggerStyle.Pulse, 10, 80, 20), new TriggerSetting(TriggerStyle.Constant, 20, 60, 15)) { Synchronized = false },
            AudioRumble = new AudioRumbleSettings { Enabled = true, Source = AudioRumbleSource.System, Preset = AudioRumblePreset.Bass, Gain = 75, Threshold = 20 },
            AppTiming = new System.Collections.Generic.Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) { [@"C:\Games\Test\Game.exe"] = true }
        };
        var settings = new Settings { Auto = true, KeepRunning = true, Profiles = [new Profile(), profile] };
        var appearance = new Appearance
        {
            Font = "Microsoft YaHei UI",
            Branches = new System.Collections.Generic.Dictionary<string, BranchPosition> { ["b1"] = new(true, 0.75, 0.5) }
        };
        var snap = new DaemonSnapshot(
            Environment.ProcessId, "1.2.0", true, true, true, settings, 1, true, false, true,
            new GeneralOptions { PadBindings = Shortcut.Defaults(), SteamAdded = ["app1"] },
            appearance, true, TriggerPair.Default, new UpdateOptions(true, true, false),
            false, "已是最新版本", "1.2.1", true, true, "已保存", "", "", "", "", "", false,
            [true, false], new System.Collections.Generic.Dictionary<Guid, OutputMode> { [layoutId] = OutputMode.DSE },
            "系统音频运行中", true, true);

        byte[] snapBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(snap, IpcProtocol.JsonContext.DaemonSnapshot);
        string snapText = System.Text.Encoding.UTF8.GetString(snapBytes);
        StringAssert.Contains(snapText, "测试<A&B>+方案");
        var decodedSnap = System.Text.Json.JsonSerializer.Deserialize(snapBytes, IpcProtocol.JsonContext.DaemonSnapshot);
        Assert.IsNotNull(decodedSnap);
        Assert.AreEqual("测试<A&B>+方案", decodedSnap.Config.Profiles[1].Name);
        Assert.AreEqual(OutputMode.DSE, decodedSnap.RememberedModes![layoutId]);
        Assert.AreEqual(new BranchPosition(true, 0.75, 0.5), decodedSnap.Look.Branches["b1"]);
        Assert.AreEqual(AudioRumblePreset.Bass, decodedSnap.Config.Profiles[1].AudioRumble.Preset);

        var presentation = new UiPresentationState(true, false, true, true, false,
            new PadRouteSpec(true, true, false, Preview: true, Shortcut: WheelShortcut.PsOptions, Bindings: [1, 2, 3]),
            TrayMenuOpen: false, OobeOpen: false);
        var entries = new[]
        {
            new InputEntry(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "□ 按下", "X 按下", OutputMode.XInput)
        };
        var rpcReply = new IpcRpcReply("r1", true, ArchiveRows: entries, Dropped: 5, Components: ["ViGEm"]);

        using var ms = new MemoryStream();
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.UiPresentation, presentation);
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.OperationEntries, entries);
        IpcProtocol.WriteJson(ms, IpcProtocol.Kind.RpcReply, rpcReply);
        ms.Position = 0;

        var pFrame = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        var decodedPres = IpcProtocol.ReadJson<UiPresentationState>(pFrame!.Value.Payload);
        Assert.IsTrue(decodedPres!.PanelActive);
        Assert.AreEqual(WheelShortcut.PsOptions, decodedPres.Route!.Shortcut);

        var eFrame = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        var decodedEntries = IpcProtocol.ReadJson<InputEntry[]>(eFrame!.Value.Payload);
        Assert.AreEqual(1, decodedEntries!.Length);
        Assert.AreEqual("□ 按下", decodedEntries[0].Raw);

        var rFrame = await IpcProtocol.ReadFrameAsync(ms, CancellationToken.None);
        var decodedReply = IpcProtocol.ReadJson<IpcRpcReply>(rFrame!.Value.Payload);
        Assert.AreEqual(1, decodedReply!.ArchiveRows!.Length);
        Assert.AreEqual("ViGEm", decodedReply.Components![0]);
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

        Assert.IsFalse(IpcProtocol.VerifyProcessPath(0, "D2X.exe"));
        Assert.IsFalse(IpcProtocol.VerifyProcessPath(-1, "D2X.exe"));
        Assert.IsFalse(IpcProtocol.VerifyProcessPath(Environment.ProcessId, "DefinitelyWrongClient.exe"));

        string pipeName = "D2X.Test." + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = server.WaitForConnectionAsync();
        await client.ConnectAsync(2000);
        await accept;

        Assert.IsFalse(IpcProtocol.VerifyClient(server, "DefinitelyWrongClient.exe"));
        Assert.IsFalse(IpcProtocol.VerifyServer(client, Environment.ProcessId + 99999));

        string currentExe = Environment.ProcessPath!;
        if (string.Equals(Path.GetFullPath(Path.GetDirectoryName(currentExe)!),
            Path.GetFullPath(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)),
            StringComparison.OrdinalIgnoreCase))
        {
            Assert.IsTrue(IpcProtocol.VerifyClient(server, Path.GetFileName(currentExe), out int clientPid));
            Assert.AreEqual(Environment.ProcessId, clientPid);
        }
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

    [TestMethod]
    public async Task IpcProtocolHandlesTruncatedStreamsNullFieldsEnumsAndUnsupportedTypes()
    {
        // Truncated header (< 4 bytes) and truncated payload (< declared frame bytes) return null cleanly.
        using (var shortHeader = new MemoryStream([1, 2]))
        {
            Assert.IsNull(await IpcProtocol.ReadFrameAsync(shortHeader, CancellationToken.None));
        }
        using (var shortPayload = new MemoryStream([10, 0, 0, 0, (byte)IpcProtocol.Kind.Command, 1, 2]))
        {
            Assert.IsNull(await IpcProtocol.ReadFrameAsync(shortPayload, CancellationToken.None));
        }

        // Unregistered types fail explicitly instead of silently falling back to reflection.
        using (var ms = new MemoryStream())
        {
            Assert.ThrowsExactly<NotSupportedException>(() => IpcProtocol.WriteJson(ms, IpcProtocol.Kind.Command, DateTime.UtcNow));
            Assert.ThrowsExactly<NotSupportedException>(() => IpcProtocol.ReadJson<DateTime>([]));
        }

        // Null optional collections/fields, special characters, and all enum variants round-trip through IpcJsonContext.
        var edgeProfile = new Profile
        {
            Name = "A<B>&\"'\\🎮",
            Exe = @"C:\Games\Edge\Game.exe",
            TriggerEffects = null,
            WhileRunning = null,
            Mode = OutputMode.Keyboard,
            Guide = GuideMethod.GameBar,
            AudioRumble = new AudioRumbleSettings { Enabled = false, Source = AudioRumbleSource.App, Preset = AudioRumblePreset.Crisp }
        };
        var edgeSnap = new DaemonSnapshot(
            Environment.ProcessId, "1.2.0", false, false, false,
            new Settings { Profiles = [new Profile(), edgeProfile] },
            0, false, true, false,
            new GeneralOptions { Wheel = WheelShortcut.ShouldersOptions },
            new Appearance(), false,
            new TriggerPair(true, new TriggerSetting(TriggerStyle.Progressive, 30, 75, 10), new TriggerSetting(TriggerStyle.Off)),
            new UpdateOptions(false, false, true),
            false, "检查失败", null, null, false, "未保存", "err<1>", "", "", "", "", false,
            BoundShortcuts: null, RememberedModes: null);

        using var stream = new MemoryStream();
        IpcProtocol.WriteJson(stream, IpcProtocol.Kind.Snapshot, edgeSnap);
        IpcProtocol.WriteJson(stream, IpcProtocol.Kind.UiPresentation, new UiPresentationState(false, false, false, false, false, null));
        IpcProtocol.WriteJson(stream, IpcProtocol.Kind.OperationEntries, new[] { new InputEntry(DateTimeOffset.UnixEpoch, null, null, "raw", "mapped", OutputMode.Direct) });
        IpcProtocol.WriteJson(stream, IpcProtocol.Kind.RpcReply, new IpcRpcReply("r-null", false, Message: "msg&<>", ArchiveRows: null, Components: null, BoundShortcuts: null));
        stream.Position = 0;

        var fSnap = await IpcProtocol.ReadFrameAsync(stream, CancellationToken.None);
        var decSnap = IpcProtocol.ReadJson<DaemonSnapshot>(fSnap!.Value.Payload)!;
        Assert.IsNull(decSnap.AvailableVersion);
        Assert.IsNull(decSnap.AlwaysAdmin);
        Assert.IsNull(decSnap.BoundShortcuts);
        Assert.IsNull(decSnap.RememberedModes);
        Assert.AreEqual("A<B>&\"'\\🎮", decSnap.Config.Profiles[1].Name);
        Assert.AreEqual(OutputMode.Keyboard, decSnap.Config.Profiles[1].Mode);
        Assert.AreEqual(GuideMethod.GameBar, decSnap.Config.Profiles[1].Guide);
        Assert.AreEqual(AudioRumblePreset.Crisp, decSnap.Config.Profiles[1].AudioRumble.Preset);
        Assert.AreEqual(WheelShortcut.ShouldersOptions, decSnap.General.Wheel);
        Assert.AreEqual(TriggerStyle.Progressive, decSnap.Triggers.Left.Style);

        var fPres = await IpcProtocol.ReadFrameAsync(stream, CancellationToken.None);
        Assert.IsNull(IpcProtocol.ReadJson<UiPresentationState>(fPres!.Value.Payload)!.Route);

        var fEntries = await IpcProtocol.ReadFrameAsync(stream, CancellationToken.None);
        var decEntries = IpcProtocol.ReadJson<InputEntry[]>(fEntries!.Value.Payload)!;
        Assert.IsNull(decEntries[0].Received);
        Assert.IsNull(decEntries[0].Submitted);

        var fReply = await IpcProtocol.ReadFrameAsync(stream, CancellationToken.None);
        var decReply = IpcProtocol.ReadJson<IpcRpcReply>(fReply!.Value.Payload)!;
        Assert.IsFalse(decReply.Ok);
        Assert.AreEqual("msg&<>", decReply.Message);
        Assert.IsNull(decReply.ArchiveRows);

        Assert.AreNotEqual(PipeOptions.None, IpcProtocol.ServerPipeOptions() & PipeOptions.Asynchronous);
    }
}
