/* The firmware update sequence, against a simulated device.
 *
 * There is no bus here on purpose. The properties worth testing are protocol
 * properties -- what is sent, in what order, what happens when the device refuses or
 * goes quiet -- and a fake device makes the interesting cases reachable. The one that
 * matters most is negative: a data frame that is not acknowledged must ABORT, because
 * retrying it writes those bytes to the following address and corrupts the image with
 * no error anywhere.
 */
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using industREAL.CAN.CANGW;
using industREAL.CAN.CORE;
using Xunit;
using static HCE.CAN.Devices.ServoDevice.Types;
using static industREAL.CAN.CANGW.CanFrameSubTypes;

namespace industREAL.CAN.Devices.Tests;

/// <summary>A device that answers the update dialect, with the failures dialled in.</summary>
internal sealed class FakeDevice : IFirmwareTransport
{
    private readonly uint _base;
    private readonly Queue<CanFrame> _inbox = new();

    public List<CanFrame> Sent { get; } = new();
    public List<int> ErasedSectors { get; } = new();
    /// <summary>address -> bytes, as the device would hold them.</summary>
    public Dictionary<uint, byte> Flash { get; } = new();

    public ushort DeviceId = 0x0484;
    public ushort FlashKb = 2048;
    public byte BootstrapSectors = 4;
    public byte ReservedSectors = 2;

    /// <summary>Stop acknowledging data frames after this many. -1 answers all of them.</summary>
    public int SilentAfterDataFrames = -1;
    /// <summary>NACK the nth prepare (1-based). 0 accepts all.</summary>
    public int NackPrepareNumber = 0;
    /// <summary>Ignore this many GetInfo requests before answering, to exercise retry.</summary>
    public int DropGetInfoCount = 0;

    private uint _writeAddr;
    private int _writeLeft;
    private int _dataFrames;
    private int _prepares;
    private int _getInfos;

    public FakeDevice(uint baseId) { _base = baseId; }

    public void Send(CanFrame frame)
    {
        Sent.Add(frame);
        uint svc = frame._canID & 0xFF;
        byte[] d = frame._data;

        switch ((ServoFunction)svc)
        {
            case ServoFunction.FwUpdGetInfo:
                if (_getInfos++ < DropGetInfoCount) return;          // silence
                Reply(svc, Info());
                return;

            case ServoFunction.FwUpdErase:
                ErasedSectors.Add(BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(0, 2)));
                Reply(svc, new byte[] { ServoFirmwareUpdater.Ack });
                return;

            case ServoFunction.FwUpdWrite:
                if (_writeLeft == 0)                                  // header phase
                {
                    _prepares++;
                    if (_prepares == NackPrepareNumber)
                    { Reply(svc, new byte[] { ServoFirmwareUpdater.Nack }); return; }
                    _writeAddr = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(0, 4));
                    _writeLeft = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4, 2));
                    Reply(svc, new byte[] { ServoFirmwareUpdater.Ack });
                    return;
                }
                // data phase: programme the bytes, then acknowledge -- unless we have
                // been told to go quiet, which is the case the SDK must not retry.
                for (int i = 0; i < d.Length && _writeLeft > 0; i++, _writeLeft--)
                    Flash[_writeAddr++] = d[i];
                _dataFrames++;
                if (SilentAfterDataFrames >= 0 && _dataFrames > SilentAfterDataFrames) return;
                Reply(svc, new byte[] { ServoFirmwareUpdater.Ack });
                return;

            case ServoFunction.FwUpdRead:
                {
                    uint addr = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(0, 4));
                    int count = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4, 2));
                    Reply(svc, new byte[] { ServoFirmwareUpdater.Ack });
                    for (int i = 0; i < count; i += 8)
                    {
                        int take = Math.Min(8, count - i);
                        var chunk = new byte[take];
                        for (int k = 0; k < take; k++)
                            chunk[k] = Flash.TryGetValue(addr + (uint)(i + k), out byte b) ? b : (byte)0xFF;
                        Reply(svc, chunk);
                    }
                    return;
                }

            case ServoFunction.SystemReset:
                return;                                               // nothing replies to a reset
        }
    }

    public Task<CanFrame?> ReceiveAsync(uint canId, TimeSpan timeout, CancellationToken ct)
    {
        while (_inbox.Count > 0)
        {
            CanFrame f = _inbox.Dequeue();
            if (f._canID == canId) return Task.FromResult<CanFrame?>(f);
        }
        return Task.FromResult<CanFrame?>(null);                      // a timeout
    }

    private byte[] Info()
    {
        var r = new byte[6];
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(0, 2), DeviceId);
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(2, 2), FlashKb);
        r[4] = BootstrapSectors;
        r[5] = ReservedSectors;
        return r;
    }

    private void Reply(uint svc, byte[] payload)
    {
        var f = new CanFrame((CanDLC)payload.Length)
        { _canID = _base | svc, _flags = CanFlags.ExtendedId };
        payload.CopyTo(f._data, 0);
        _inbox.Enqueue(f);
    }
}

public class FirmwareUpdateTests
{
    private static readonly uint Base = ServoAddressing.Default;

    private static ServoFirmwareUpdater Updater(FakeDevice dev, int retries = 3) =>
        new(dev, Base, TimeSpan.FromMilliseconds(50), retries);

    /// <summary>An image the size of one sector, with a recognisable pattern and a gap.</summary>
    private static byte[] Image(int bytes = 512)
    {
        var img = new byte[bytes];
        for (int i = 0; i < bytes; i++) img[i] = (byte)(i & 0xFF);
        // an erased run in the middle, which the segmenter must skip
        for (int i = 128; i < 192; i++) img[i] = 0xFF;
        return img;
    }

    [Fact]
    public void GeometryComesFromGetInfo()
    {
        var dev = new FakeDevice(Base);
        FirmwareGeometry geo = Updater(dev).GetGeometryAsync().GetAwaiter().GetResult();

        Assert.Equal(0x0484, geo.DeviceId);
        Assert.Equal(256, geo.TotalSectors);                  // 2048 kB / 8 kB
        Assert.Equal(125, geo.AppSectors);                    // (256 - 4 - 2) / 2
        Assert.Equal(4, geo.AppSector);
        Assert.Equal(129, geo.UpdSector);
        Assert.Equal(FirmwareGeometry.FlashBase + 4u * 8192, geo.AppStart);
        Assert.Equal(FirmwareGeometry.FlashBase + 129u * 8192, geo.UpdStart);
    }

    [Fact]
    public void ImplausibleGeometryIsRefusedRatherThanProgrammed()
    {
        // Every address in the sequence is computed from these four numbers, so a device
        // answering with nonsense must not be written to on the strength of it.
        var dev = new FakeDevice(Base) { FlashKb = 16, BootstrapSectors = 4, ReservedSectors = 2 };
        Assert.Throws<FirmwareUpdateException>(
            () => Updater(dev).GetGeometryAsync().GetAwaiter().GetResult());
    }

    [Fact]
    public void IdempotentRequestsRetryOnSilence()
    {
        var dev = new FakeDevice(Base) { DropGetInfoCount = 2 };
        FirmwareGeometry geo = Updater(dev, retries: 3).GetGeometryAsync().GetAwaiter().GetResult();
        Assert.Equal(0x0484, geo.DeviceId);
        Assert.Equal(3, dev.Sent.Count(f => (f._canID & 0xFF) == (byte)ServoFunction.FwUpdGetInfo));
    }

    [Fact]
    public void IdempotentRequestsGiveUpAfterTheirRetries()
    {
        var dev = new FakeDevice(Base) { DropGetInfoCount = 99 };
        var ex = Assert.Throws<FirmwareUpdateException>(
            () => Updater(dev, retries: 2).GetGeometryAsync().GetAwaiter().GetResult());
        Assert.Contains("2 attempt", ex.Message);
        Assert.Equal(2, dev.Sent.Count(f => (f._canID & 0xFF) == (byte)ServoFunction.FwUpdGetInfo));
    }

    [Fact]
    public void ADataFrameIsNeverRetried()
    {
        /* The property this class exists for. The device advances its program pointer per
         * accepted frame and flash cannot be rewritten without an erase, so re-sending a
         * frame whose ACK was lost writes those bytes to the NEXT address -- every byte
         * after it shifted by eight, and no error raised anywhere. The sequence must
         * abort instead and say why. */
        var dev = new FakeDevice(Base) { SilentAfterDataFrames = 3 };
        var up = Updater(dev, retries: 3);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();

        var ex = Assert.Throws<FirmwareUpdateException>(
            () => up.WriteImageAsync(geo, Image()).GetAwaiter().GetResult());

        Assert.Contains("Retrying a data frame is unsafe", ex.Message);
        Assert.Contains("fresh erase", ex.Message);
        // Exactly four data frames on the wire: three acknowledged, the fourth unanswered
        // and not repeated. With retries it would be six.
        int dataFrames = dev.Sent.Count(f => (f._canID & 0xFF) == (byte)ServoFunction.FwUpdWrite
                                             && f._data.Length == 8);
        Assert.Equal(4, dataFrames);
    }

    [Fact]
    public void ANackedPrepareStopsTheWrite()
    {
        var dev = new FakeDevice(Base) { NackPrepareNumber = 1 };
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();

        var ex = Assert.Throws<FirmwareUpdateException>(
            () => up.WriteImageAsync(geo, Image()).GetAwaiter().GetResult());
        Assert.Contains("NACK", ex.Message);
        Assert.Empty(dev.Flash);                               // nothing programmed
    }

    [Fact]
    public void SegmentationSkipsErasedQuadWordsAndStaysAligned()
    {
        var segments = ServoFirmwareUpdater.Segment(Image());

        Assert.Equal(2, segments.Count);                       // the 0xFF run splits it
        Assert.Equal((0, 128), (segments[0].Offset, segments[0].Length));
        Assert.Equal((192, 320), (segments[1].Offset, segments[1].Length));
        foreach (var (offset, length) in segments)
        {
            Assert.Equal(0, offset % ServoFirmwareUpdater.QuadWord);
            Assert.Equal(0, length % ServoFirmwareUpdater.QuadWord);
            Assert.InRange(length, 1, ServoFirmwareUpdater.MaxWriteSegment);
        }
    }

    [Fact]
    public void AnUnalignedPrepareIsRefusedBeforeItReachesTheBus()
    {
        // The device NACKs an unaligned address; catching it here says which call was
        // wrong instead of reporting a refusal from the far end.
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        Assert.Throws<ArgumentException>(
            () => up.PrepareWriteAsync(FirmwareGeometry.FlashBase + 8, 16).GetAwaiter().GetResult());
        Assert.Empty(dev.Sent);
    }

    [Fact]
    public void TheWholeStagingRegionIsErased()
    {
        // Not just the sectors the image covers: the bootstrap's CRC-32 spans the entire
        // region including padding, so one stale byte outside the image fails it.
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();
        up.EraseUpdRegionAsync(geo).GetAwaiter().GetResult();

        Assert.Equal(geo.UpdSectors, dev.ErasedSectors.Count);
        Assert.Equal(geo.UpdSector, dev.ErasedSectors.First());
        Assert.Equal(geo.UpdSector + geo.UpdSectors - 1, dev.ErasedSectors.Last());
    }

    [Fact]
    public void WrittenBytesLandAtTheirStagingAddresses()
    {
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();
        byte[] img = Image();

        int written = up.WriteImageAsync(geo, img).GetAwaiter().GetResult();

        Assert.Equal(448, written);                            // 512 less the 64-byte gap
        for (int i = 0; i < img.Length; i++)
        {
            bool inGap = i >= 128 && i < 192;
            uint addr = geo.UpdStart + (uint)i;
            if (inGap) Assert.False(dev.Flash.ContainsKey(addr));
            else Assert.Equal(img[i], dev.Flash[addr]);
        }
    }

    [Fact]
    public void VerifyReadsBackTheWrittenSegmentsAndPasses()
    {
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();
        byte[] img = Image();
        up.WriteImageAsync(geo, img).GetAwaiter().GetResult();

        up.VerifyImageAsync(geo, img).GetAwaiter().GetResult();   // no throw
    }

    [Fact]
    public void VerifyCatchesAByteThatDidNotStick()
    {
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();
        byte[] img = Image();
        up.WriteImageAsync(geo, img).GetAwaiter().GetResult();

        dev.Flash[geo.UpdStart + 64] ^= 0xFF;                     // a flipped byte
        var ex = Assert.Throws<FirmwareUpdateException>(
            () => up.VerifyImageAsync(geo, img).GetAwaiter().GetResult());
        Assert.Contains("verify failed", ex.Message);
    }

    [Fact]
    public void AnImageTooLargeForTheRegionIsRefused()
    {
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();

        var ex = Assert.Throws<FirmwareUpdateException>(
            () => up.WriteImageAsync(geo, new byte[geo.UpdSize + 16]).GetAwaiter().GetResult());
        Assert.Contains("staging region", ex.Message);
    }

    [Fact]
    public void AnImageThatIsNotQuadWordSizedIsRefused()
    {
        // An industREAL build is padded to the region. A length that is not a multiple of
        // 16 means this is not one, and writing it would leave a partial quad-word.
        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        FirmwareGeometry geo = up.GetGeometryAsync().GetAwaiter().GetResult();

        var ex = Assert.Throws<FirmwareUpdateException>(
            () => up.WriteImageAsync(geo, new byte[500]).GetAwaiter().GetResult());
        Assert.Contains("multiple of 16", ex.Message);
    }

    [Fact]
    public void AnAliasingBaseIdIsRefusedAtConstruction()
    {
        var dev = new FakeDevice(0x0020010);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ServoFirmwareUpdater(dev, 0x0020010));
    }

    /// <summary>Collects reports on the calling thread.</summary>
    /// <remarks>
    /// Not Progress&lt;T&gt;: that posts to a synchronization context or the thread pool,
    /// so the reports arrive after the sequence returns and in no guaranteed order. The
    /// first version of this test slept 50 ms and hoped, which is a test that fails on a
    /// loaded machine rather than when the code is wrong.
    /// </remarks>
    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Reports { get; } = new();
        public void Report(T value) => Reports.Add(value);
    }

    [Fact]
    public void TheFullSequenceRunsInOrderAndEndsWithAReset()
    {
        var dev = new FakeDevice(Base);
        var progress = new SyncProgress<FirmwareProgress>();

        var up = Updater(dev);
        up.UpdateAsync(Image(), verify: true, progress).GetAwaiter().GetResult();

        var seen = new List<FirmwarePhase>();
        foreach (var r in progress.Reports)
            if (seen.Count == 0 || seen[^1] != r.Phase) seen.Add(r.Phase);

        Assert.Equal(new[] { FirmwarePhase.Info, FirmwarePhase.Erase, FirmwarePhase.Write,
                             FirmwarePhase.Verify, FirmwarePhase.Reset }, seen);
        Assert.Contains(dev.Sent, f => (f._canID & 0xFF) == (byte)ServoFunction.SystemReset);
        Assert.Equal((byte)ServoFunction.SystemReset, (byte)(dev.Sent[^1]._canID & 0xFF));
    }

    [Fact]
    public void EnterBootloaderIsNotReachableThroughThisSdk()
    {
        // 0x0E resets into the ST ROM bootloader, which would accept an image industREAL
        // did not sign. It is not in the enum, not in the DBC, and nothing here sends it.
        Assert.DoesNotContain("EnterBootloader",
            Enum.GetNames(typeof(ServoFunction)));

        var dev = new FakeDevice(Base);
        var up = Updater(dev);
        up.UpdateAsync(Image(), verify: true).GetAwaiter().GetResult();
        Assert.DoesNotContain(dev.Sent, f => (f._canID & 0xFF) == 0x0E);
    }
}
