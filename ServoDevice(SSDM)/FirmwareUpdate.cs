/* Field firmware update for SSDM-05 over classic CAN.
 *
 * This lives in the SDK rather than in an application on purpose. The sequence has
 * three properties that are easy to get wrong and expensive to get wrong:
 *
 *  1. Write addresses and byte counts are QUAD-WORD granular -- 16 bytes -- not word
 *     and not sector. An unaligned prepare is NACKed.
 *  2. A data frame must NEVER be retried. The device advances its program pointer per
 *     accepted frame and flash cannot be rewritten without an erase, so a blind retry
 *     writes the same eight bytes to the following address and corrupts the image
 *     silently. Only the idempotent requests -- info, erase, prepare -- retry.
 *  3. The whole UPD region must be erased before writing, because the bootstrap's
 *     CRC-32 covers the entire region including the 0xFF padding between the code and
 *     the CRC word. One stale byte anywhere fails the check after reset.
 *
 * The image is opaque here. It is a signed industREAL build that the application
 * fetches; this code writes its bytes unchanged and in order and does not parse,
 * assemble or append to it. Its internal layout -- where the CRC sits, how the
 * signature is placed -- belongs to the build, and a host that depended on knowing it
 * would break on the next one.
 *
 * Protocol source: the container's comformat/can/fwupd.json. Timing and granularity
 * come from the reference loader (references/ssdm-can-loader/ssdm_can_loader.py),
 * which is the implementation that has run against real hardware.
 */
using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Threading;
using System.Threading.Tasks;

using industREAL.CAN.CORE;
using static HCE.CAN.Devices.ServoDevice.Types;

namespace industREAL.CAN.CANGW
{
    /// <summary>Sending one frame and awaiting the reply that shares its identifier.</summary>
    /// <remarks>
    /// The update dialect is strictly stop-and-wait on a single CAN id per service, which
    /// the event-driven <see cref="CanDispatcher"/> does not express. Rather than bend the
    /// dispatcher, the updater talks to this and an adapter bridges the two -- which also
    /// makes the sequence testable against a simulated device instead of a bus.
    /// </remarks>
    public interface IFirmwareTransport
    {
        void Send(CanFrame frame);

        /// <summary>The next frame with this identifier, or null if none arrives in time.</summary>
        Task<CanFrame?> ReceiveAsync(uint canId, TimeSpan timeout, CancellationToken ct);
    }

    /// <summary>Raised for any refusal or stall in the update sequence.</summary>
    public sealed class FirmwareUpdateException : Exception
    {
        public FirmwareUpdateException(string message) : base(message) { }
    }

    /// <summary>Flash partitioning, derived from FWUPD_GetInfo.</summary>
    public sealed class FirmwareGeometry
    {
        public const uint FlashBase = 0x08000000u;

        /// <summary>8 kB, fixed for the STM32H5 family.</summary>
        public const int SectorSize = 8192;

        public ushort DeviceId { get; }
        public int FlashKb { get; }
        public int BootstrapSectors { get; }
        public int ReservedSectors { get; }

        public int TotalSectors { get; }
        public int AppSector { get; }
        public int AppSectors { get; }
        public uint AppStart { get; }
        public int AppSize { get; }
        public int UpdSector { get; }
        public int UpdSectors { get; }
        public uint UpdStart { get; }
        public int UpdSize { get; }

        public FirmwareGeometry(ushort deviceId, int flashKb, int bootstrapSectors, int reservedSectors)
        {
            DeviceId = deviceId;
            FlashKb = flashKb;
            BootstrapSectors = bootstrapSectors;
            ReservedSectors = reservedSectors;

            TotalSectors = flashKb * 1024 / SectorSize;
            int usable = TotalSectors - bootstrapSectors - reservedSectors;
            // A device that answers with nonsense must not be programmed on the strength
            // of it: every address below is computed from these four numbers.
            if (usable < 2)
                throw new FirmwareUpdateException(
                    $"implausible flash geometry: total={TotalSectors} bootstrap={bootstrapSectors} " +
                    $"reserved={reservedSectors} (usable={usable})");

            AppSectors = usable / 2;
            AppSector = bootstrapSectors;
            AppStart = FlashBase + (uint)(bootstrapSectors * SectorSize);
            AppSize = AppSectors * SectorSize;

            UpdSectors = AppSectors;
            UpdSector = AppSector + AppSectors;
            UpdStart = FlashBase + (uint)(UpdSector * SectorSize);
            UpdSize = UpdSectors * SectorSize;
        }

        public override string ToString() =>
            $"device 0x{DeviceId:X4}, {FlashKb} kB flash, {TotalSectors} sectors; " +
            $"APP @0x{AppStart:X8} ({AppSize / 1024} kB), UPD @0x{UpdStart:X8} ({UpdSize / 1024} kB)";
    }

    /// <summary>Where the sequence is, for a progress display.</summary>
    public enum FirmwarePhase { Info, Erase, Write, Verify, Reset }

    public readonly struct FirmwareProgress
    {
        public FirmwarePhase Phase { get; }
        public int Done { get; }
        public int Total { get; }
        public string Unit { get; }

        public FirmwareProgress(FirmwarePhase phase, int done, int total, string unit)
        { Phase = phase; Done = done; Total = total; Unit = unit; }

        public override string ToString() => $"{Phase}: {Done}/{Total} {Unit}";
    }

    /// <summary>
    /// Drives the SSDM-05 firmware update sequence: read the geometry, erase the staging
    /// region, write the image, optionally read it back, reset.
    /// </summary>
    public sealed class ServoFirmwareUpdater
    {
        /// <summary>Write address and size granularity. Not a word, not a sector.</summary>
        public const int QuadWord = 16;

        /// <summary>Largest prepare count: the field is u16, and it must stay quad-word granular.</summary>
        public const int MaxWriteSegment = 0xFFF0;

        public const byte Ack = 0x01;
        public const byte Nack = 0xFF;

        private static readonly byte[] ErasedQuadWord = CreateErased();
        private static byte[] CreateErased()
        {
            var e = new byte[QuadWord];
            for (int i = 0; i < e.Length; i++) e[i] = 0xFF;
            return e;
        }

        private readonly IFirmwareTransport _transport;
        private readonly uint _baseId;
        private readonly TimeSpan _timeout;
        private readonly int _retries;

        /// <param name="baseId">
        /// The drive's base identifier, 0x100-aligned. Use
        /// <see cref="CanFrameSubTypes.ServoAddressing.FromIndex"/>.
        /// </param>
        /// <param name="timeout">Per-reply timeout. The reference loader uses 1 s.</param>
        /// <param name="retries">
        /// Attempts for IDEMPOTENT requests only -- info, erase, prepare. Data frames are
        /// never retried whatever this says.
        /// </param>
        public ServoFirmwareUpdater(IFirmwareTransport transport, uint baseId,
                                    TimeSpan? timeout = null, int retries = 3)
        {
            if (!CanFrameSubTypes.ServoAddressing.IsValid(baseId))
                throw new ArgumentOutOfRangeException(
                    nameof(baseId), baseId,
                    $"servo base ID must be 0x{CanFrameSubTypes.ServoAddressing.First:X}.." +
                    $"0x{CanFrameSubTypes.ServoAddressing.Last:X} stepped by " +
                    $"0x{CanFrameSubTypes.ServoAddressing.Stride:X} (low byte zero)");
            if (retries < 1) throw new ArgumentOutOfRangeException(nameof(retries));

            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _baseId = baseId;
            _timeout = timeout ?? TimeSpan.FromSeconds(1);
            _retries = retries;
        }

        private uint IdFor(ServoFunction fn) => _baseId | (byte)fn;

        private CanFrame Frame(ServoFunction fn, ReadOnlySpan<byte> payload)
        {
            var f = new CanFrame((CanDLC)payload.Length)
            {
                _canID = IdFor(fn),
                _flags = CanFlags.ExtendedId,
                _channel = CanInterface.A,
            };
            payload.CopyTo(f._data);
            return f;
        }

        /// <summary>One attempt: send, await the reply on the same id.</summary>
        private async Task<byte[]?> TryOnceAsync(ServoFunction fn, ReadOnlyMemory<byte> payload,
                                                 CancellationToken ct)
        {
            _transport.Send(Frame(fn, payload.Span));
            CanFrame? reply = await _transport.ReceiveAsync(IdFor(fn), _timeout, ct)
                                             .ConfigureAwait(false);
            return reply?._data;
        }

        /// <summary>Send and retry on timeout. IDEMPOTENT requests only.</summary>
        private async Task<byte[]> ExchangeAsync(ServoFunction fn, ReadOnlyMemory<byte> payload,
                                                 string what, CancellationToken ct)
        {
            for (int attempt = 1; attempt <= _retries; attempt++)
            {
                byte[]? reply = await TryOnceAsync(fn, payload, ct).ConfigureAwait(false);
                if (reply is not null) return reply;
            }
            throw new FirmwareUpdateException(
                $"{what}: no reply within {_timeout.TotalSeconds:0.##}s after {_retries} attempt(s)");
        }

        private static void CheckAck(byte[] reply, string what)
        {
            if (reply.Length == 0)
                throw new FirmwareUpdateException($"{what}: empty reply");
            if (reply[0] == Ack) return;
            if (reply[0] == Nack)
                throw new FirmwareUpdateException($"{what}: device returned NACK");
            // The update services use their own one-byte ACK/NACK, which is neither the
            // generic Ack service's result codes nor the parameter result codes. Three
            // code spaces, one decoder each.
            throw new FirmwareUpdateException(
                $"{what}: unexpected reply byte 0x{reply[0]:X2} (expected ACK 0x01 or NACK 0xFF)");
        }

        // -- protocol operations ----------------------------------------------------

        /// <summary>FWUPD_GetInfo (0x0A). The flash partitioning every address derives from.</summary>
        public async Task<FirmwareGeometry> GetGeometryAsync(CancellationToken ct = default)
        {
            byte[] reply = await ExchangeAsync(ServoFunction.FwUpdGetInfo, ReadOnlyMemory<byte>.Empty,
                                               "GetInfo", ct).ConfigureAwait(false);
            if (reply.Length < 6)
                throw new FirmwareUpdateException(
                    $"GetInfo: short reply ({reply.Length} bytes, expected 6)");

            ushort deviceId = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(0, 2));
            ushort flashKb = BinaryPrimitives.ReadUInt16BigEndian(reply.AsSpan(2, 2));
            return new FirmwareGeometry(deviceId, flashKb, reply[4], reply[5]);
        }

        /// <summary>FWUPD_EraseMemory (0x0B) for one sector.</summary>
        public async Task EraseSectorAsync(int sector, CancellationToken ct = default)
        {
            var payload = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(payload, (ushort)sector);
            byte[] reply = await ExchangeAsync(ServoFunction.FwUpdErase, payload,
                                               $"erase sector {sector}", ct).ConfigureAwait(false);
            CheckAck(reply, $"erase sector {sector}");
        }

        /// <summary>
        /// Erase the whole staging region. All of it, every time: the bootstrap's CRC
        /// covers the entire region including padding, so a stale byte outside the image
        /// still fails the check after reset.
        /// </summary>
        public async Task EraseUpdRegionAsync(FirmwareGeometry geo,
                                              IProgress<FirmwareProgress>? progress = null,
                                              CancellationToken ct = default)
        {
            for (int k = 0; k < geo.UpdSectors; k++)
            {
                await EraseSectorAsync(geo.UpdSector + k, ct).ConfigureAwait(false);
                progress?.Report(new FirmwareProgress(FirmwarePhase.Erase, k + 1, geo.UpdSectors, "sectors"));
            }
        }

        /// <summary>
        /// Runs of consecutive non-erased quad-words, as (offset, length) into the image.
        /// </summary>
        /// <remarks>
        /// All-0xFF quad-words are skipped because the region was just erased to 0xFF, so
        /// writing them changes nothing and costs two round-trips each under stop-and-wait.
        /// Breaking on every erased quad-word is the bandwidth-optimal split: a prepare
        /// costs one round-trip, each skipped quad-word saves two.
        /// </remarks>
        public static List<(int Offset, int Length)> Segment(ReadOnlySpan<byte> image)
        {
            var segments = new List<(int, int)>();
            int n = image.Length;
            int i = 0;
            while (i < n)
            {
                int qw = Math.Min(QuadWord, n - i);
                if (image.Slice(i, qw).SequenceEqual(ErasedQuadWord.AsSpan(0, qw)))
                {
                    i += QuadWord;
                    continue;
                }
                int start = i;
                int len = 0;
                while (i < n && len < MaxWriteSegment)
                {
                    int w = Math.Min(QuadWord, n - i);
                    if (image.Slice(i, w).SequenceEqual(ErasedQuadWord.AsSpan(0, w))) break;
                    len += w;
                    i += QuadWord;
                }
                segments.Add((start, len));
            }
            return segments;
        }

        /// <summary>FWUPD_WriteMemory (0x0C) header phase: address and byte count.</summary>
        public async Task PrepareWriteAsync(uint address, int count, CancellationToken ct = default)
        {
            if (address % QuadWord != 0)
                throw new ArgumentException(
                    $"write address 0x{address:X8} is not {QuadWord}-byte aligned; the device NACKs it",
                    nameof(address));
            if (count <= 0 || count > MaxWriteSegment)
                throw new ArgumentOutOfRangeException(nameof(count), count,
                    $"byte count must be 1..{MaxWriteSegment}");

            var payload = new byte[6];
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), address);
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(4, 2), (ushort)count);
            byte[] reply = await ExchangeAsync(ServoFunction.FwUpdWrite, payload,
                                               $"prepare write @0x{address:X8} ({count} B)", ct)
                                 .ConfigureAwait(false);
            CheckAck(reply, $"prepare write @0x{address:X8}");
        }

        /// <summary>
        /// One 8-byte data frame of the write stream. Sent ONCE -- never retried.
        /// </summary>
        /// <remarks>
        /// The device advances its program pointer per accepted frame, and programmed flash
        /// cannot be rewritten without an erase. A retry after a lost ACK would therefore
        /// write these eight bytes to the NEXT address and corrupt the image without any
        /// error, so a timeout here has to abort the run. Re-run from a fresh erase.
        /// </remarks>
        public async Task WriteDataFrameAsync(ReadOnlyMemory<byte> eightBytes, CancellationToken ct = default)
        {
            if (eightBytes.Length is < 1 or > 8)
                throw new ArgumentException("a data frame carries 1..8 bytes", nameof(eightBytes));

            byte[]? reply = await TryOnceAsync(ServoFunction.FwUpdWrite, eightBytes, ct)
                                  .ConfigureAwait(false);
            if (reply is null)
                throw new FirmwareUpdateException(
                    $"write data frame: no ACK within {_timeout.TotalSeconds:0.##}s. " +
                    "Retrying a data frame is unsafe -- the device has advanced its program " +
                    "pointer and flash cannot be rewritten without an erase. Re-run the " +
                    "update from a fresh erase.");
            CheckAck(reply, "write data frame");
        }

        /// <summary>Write the image into the staging region.</summary>
        public async Task<int> WriteImageAsync(FirmwareGeometry geo, ReadOnlyMemory<byte> image,
                                               IProgress<FirmwareProgress>? progress = null,
                                               CancellationToken ct = default)
        {
            if (image.Length > geo.UpdSize)
                throw new FirmwareUpdateException(
                    $"image is {image.Length} bytes and the staging region is {geo.UpdSize}");
            if (image.Length % QuadWord != 0)
                throw new FirmwareUpdateException(
                    $"image length {image.Length} is not a multiple of {QuadWord}; " +
                    "an industREAL build is padded to the region, so this is not one");

            var segments = Segment(image.Span);
            int total = 0;
            foreach (var (_, len) in segments) total += len;

            int written = 0;
            foreach (var (offset, len) in segments)
            {
                await PrepareWriteAsync(geo.UpdStart + (uint)offset, len, ct).ConfigureAwait(false);
                for (int j = 0; j < len; j += 8)
                {
                    int take = Math.Min(8, len - j);
                    await WriteDataFrameAsync(image.Slice(offset + j, take), ct).ConfigureAwait(false);
                    written += take;
                    progress?.Report(new FirmwareProgress(FirmwarePhase.Write, written, total, "bytes"));
                }
            }
            return written;
        }

        /// <summary>
        /// FWUPD_ReadMemory (0x0D): prepare, then collect the streamed 8-byte frames.
        /// </summary>
        /// <remarks>Both periodic reports pause while a read stream is in progress.</remarks>
        public async Task<byte[]> ReadMemoryAsync(uint address, int count, CancellationToken ct = default)
        {
            var payload = new byte[6];
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), address);
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(4, 2), (ushort)count);

            // Not retried: a second prepare while the first stream is arriving cannot be
            // told apart from the stream itself, since both share the identifier.
            byte[]? ack = await TryOnceAsync(ServoFunction.FwUpdRead, payload, ct).ConfigureAwait(false);
            if (ack is null)
                throw new FirmwareUpdateException($"read @0x{address:X8}: no ACK");
            CheckAck(ack, $"read @0x{address:X8}");

            var outBuf = new byte[count];
            int got = 0;
            while (got < count)
            {
                CanFrame? f = await _transport.ReceiveAsync(IdFor(ServoFunction.FwUpdRead), _timeout, ct)
                                              .ConfigureAwait(false);
                if (f is null)
                    throw new FirmwareUpdateException(
                        $"read @0x{address:X8}: stream stalled at {got}/{count} bytes");
                int take = Math.Min(f._data.Length, count - got);
                Array.Copy(f._data, 0, outBuf, got, take);
                got += take;
            }
            return outBuf;
        }

        /// <summary>Read back the written segments and compare. Erased gaps are not read.</summary>
        public async Task VerifyImageAsync(FirmwareGeometry geo, ReadOnlyMemory<byte> image,
                                           IProgress<FirmwareProgress>? progress = null,
                                           CancellationToken ct = default)
        {
            var segments = Segment(image.Span);
            int total = 0;
            foreach (var (_, len) in segments) total += len;

            int done = 0;
            foreach (var (offset, len) in segments)
            {
                byte[] back = await ReadMemoryAsync(geo.UpdStart + (uint)offset, len, ct)
                                    .ConfigureAwait(false);
                // An array, not a Span: a ref-struct local is not allowed in an async
                // method before C# 13, and verify is not a hot path.
                byte[] expect = image.Slice(offset, len).ToArray();
                for (int i = 0; i < len; i++)
                    if (back[i] != expect[i])
                        throw new FirmwareUpdateException(
                            $"verify failed at 0x{geo.UpdStart + (uint)(offset + i):X8}: " +
                            $"wrote 0x{expect[i]:X2}, read 0x{back[i]:X2}");
                done += len;
                progress?.Report(new FirmwareProgress(FirmwarePhase.Verify, done, total, "bytes"));
            }
        }

        /// <summary>
        /// SysReset (0x0F). The bootstrap validates the staged image's CRC-32 and copies it
        /// over the application region, so this is what makes the update take effect.
        /// </summary>
        public Task ResetAsync(CancellationToken ct = default)
        {
            // Fire and forget by design: the device resets, so there is nothing to reply.
            _transport.Send(Frame(ServoFunction.SystemReset, new byte[] { 1 }));
            return Task.CompletedTask;
        }

        /// <summary>
        /// The whole sequence: geometry, erase, write, optional verify, reset.
        /// </summary>
        /// <param name="image">
        /// A signed industREAL build, written byte for byte. Not parsed, not modified.
        /// </param>
        public async Task<FirmwareGeometry> UpdateAsync(ReadOnlyMemory<byte> image,
                                                        bool verify = true,
                                                        IProgress<FirmwareProgress>? progress = null,
                                                        CancellationToken ct = default)
        {
            progress?.Report(new FirmwareProgress(FirmwarePhase.Info, 0, 1, "device"));
            FirmwareGeometry geo = await GetGeometryAsync(ct).ConfigureAwait(false);
            progress?.Report(new FirmwareProgress(FirmwarePhase.Info, 1, 1, "device"));

            await EraseUpdRegionAsync(geo, progress, ct).ConfigureAwait(false);
            await WriteImageAsync(geo, image, progress, ct).ConfigureAwait(false);
            if (verify) await VerifyImageAsync(geo, image, progress, ct).ConfigureAwait(false);

            progress?.Report(new FirmwareProgress(FirmwarePhase.Reset, 0, 1, "device"));
            await ResetAsync(ct).ConfigureAwait(false);
            progress?.Report(new FirmwareProgress(FirmwarePhase.Reset, 1, 1, "device"));
            return geo;
        }
    }
}
