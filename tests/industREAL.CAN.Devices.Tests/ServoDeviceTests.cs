using industREAL.CAN.CANGW;
using industREAL.CAN.CORE;
using Xunit;
using static HCE.CAN.Devices.ServoDevice.Types;
using static industREAL.CAN.CANGW.CanFrameSubTypes;

namespace industREAL.CAN.Devices.Tests;

public class ServoDeviceTests
{
    private const uint Base = ServoAddressing.Default;   // 0x20000

    private static CanFrame Report(uint baseId, ServoFunction fn, params byte[] payload)
    {
        var f = new CanFrame((CanDLC)payload.Length)
        {
            _canID = baseId | (uint)fn,
            _flags = CanFlags.ExtendedId,
        };
        payload.CopyTo(f._data, 0);
        return f;
    }

    [Fact]
    public void DerivesFromTheSharedCoreBaseClass()
    {
        // Regression: devices/iCanDevice.cs declared a second CanDeviceBase in
        // namespace industREAL.CAN.CANGW that shadowed the one in CORE, so device
        // classes did not derive from the type the dispatcher and CORE use.
        Assert.IsAssignableFrom<industREAL.CAN.CORE.CanDeviceBase>(new ServoDevice(Base));
    }

    [Fact]
    public void NickNameReachesThePubliclyVisibleMember()
    {
        // Regression: a get-only `nickName` property shadowed the inherited field,
        // so the constructor argument was invisible through the derived type.
        var servo = new ServoDevice(Base, "axis-0");
        Assert.Equal("axis-0", servo.nickName);
    }

    [Fact]
    public void StateReportUpdatesTheMeasuredValues()
    {
        var servo = new ServoDevice(Base);
        // position 0x00010203 big-endian, velocity 0x0405, voltage 6, temp 7
        servo.HandleMessage(Report(Base, ServoFunction.StateReport,
                                   0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 6, 7));

        Assert.Equal(0x00010203, servo.ActualPosition);
        Assert.Equal(0x0405, servo.CurrentVelocity);
        Assert.Equal(6f, servo.measuredVoltage);
        Assert.Equal(7f, servo.measuredTemperaturePcb);
    }

    [Fact]
    public void StateReportBytesFourAndFiveAreVelocityNotCurrent()
    {
        // This case is the defect stated as a test. Those two bytes were decoded
        // into `measuredCurrent`, so an application asking for current got velocity.
        // Phase current is not in the state report at all -- it is parameters 39/40,
        // in mA, read with ParamRead 0x11.
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StateReport,
                                   0, 0, 0, 0, 0x01, 0x2C, 24, 30));

        Assert.Equal(300, servo.CurrentVelocity);
        Assert.Null(typeof(ServoDevice).GetProperty("measuredCurrent"));
    }

    [Fact]
    public void NegativeVelocityDecodesAsNegative()
    {
        // It was read as a ushort, so the reverse half of the range surfaced as a
        // number just under 65536 -- which looks like a plausible reading, not a
        // decode bug, and that is what made it survive.
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StateReport,
                                   0, 0, 0, 0, 0xFF, 0xD4, 24, 30));

        Assert.Equal(-44, servo.CurrentVelocity);
    }

    [Fact]
    public void NegativePositionDecodesAsNegative()
    {
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StateReport,
                                   0xFF, 0xFF, 0xFF, 0xFE, 0, 0, 24, 30));

        Assert.Equal(-2, servo.ActualPosition);
    }

    [Fact]
    public void PeriodicReportMakesTheDeviceAvailable()
    {
        // Regression: liveness never updated because the base class ownership test
        // could not match an ID carrying a function code.
        var servo = new ServoDevice(Base);
        Assert.False(servo.isAvailable());

        servo.HandleMessage(Report(Base, ServoFunction.StateReport,
                                   0, 0, 0, 0, 0, 0, 0, 0));

        Assert.True(servo.isAvailable());
    }

    [Fact]
    public void StatusReportDecodesFaultsAndStateFlags()
    {
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StatusReport,
                                   0x00, 0x22, 1, 0, 1, 0));

        Assert.Equal((ServoFaultFlags)0x0022, servo.faults);
        Assert.True(servo.isEnabled);
        Assert.False(servo.isHoming);
        Assert.True(servo.isCalibrating);
        Assert.False(servo.isHomeDone);
    }

    [Fact]
    public void StatusReportNamesTheImonOffsetFault()
    {
        // Firmware bit 13: the current-sense offset was out of range at start-up (fatal).
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StatusReport,
                                   0x20, 0x01, 0, 0, 0, 0));

        Assert.Equal(ServoFaultFlags.ImonOffset | ServoFaultFlags.Any, servo.faults);
        Assert.Equal("Any, ImonOffset", servo.faults.ToString());
        Assert.True(ServoFaultFlags.All.HasFlag(ServoFaultFlags.ImonOffset));
    }

    [Fact]
    public void AShortStateReportIsRejectedRatherThanMisdecoded()
    {
        // Regression: an 8-byte payload was assumed unconditionally, so a short
        // frame threw IndexOutOfRange into a catch that swallowed it.
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.StateReport, 1, 2, 3, 4));

        Assert.Equal(0, servo.ActualPosition);
        Assert.Equal(0, servo.CurrentVelocity);
        Assert.True(servo.isAvailable());   // still a frame from this device
    }

    [Fact]
    public void AFrameForAnotherServoIsIgnored()
    {
        // The next servo is one STRIDE away. 0x20010 used to stand in for "another
        // servo" here, which was the same mistake as the base-ID enum: 0x20010 is
        // this device's own FirmwareVersion reply.
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(ServoAddressing.FromIndex(1), ServoFunction.StateReport,
                                   9, 9, 9, 9, 9, 9, 9, 9));

        Assert.Equal(0, servo.ActualPosition);
        Assert.False(servo.isAvailable());
    }

    [Fact]
    public void ServicesAboveTheLowNibbleReachTheDevice()
    {
        // With CORE's old four-bit function mask, everything from FirmwareVersion
        // 0x10 upwards was rejected as belonging to another device. Nothing decodes
        // them yet, but the device must at least SEE them -- otherwise parameter
        // access and every acknowledged command time out with the reply on the bus.
        var servo = new ServoDevice(Base);

        foreach (var fn in new[] { ServoFunction.FirmwareVersion, ServoFunction.ParamRead,
                                   ServoFunction.ParamWrite, ServoFunction.Store,
                                   ServoFunction.Ack })
        {
            var fresh = new ServoDevice(Base);
            fresh.HandleMessage(Report(Base, fn, 1, 2));
            Assert.True(fresh.isAvailable(), $"service 0x{(byte)fn:X} was not accepted");
        }
    }

    [Fact]
    public void GetPeriodicOutputIsNullUntilActivated()
    {
        var servo = new ServoDevice(Base);
        Assert.Null(servo.getPeriodicOutput());

        servo.Activate();
        Assert.NotNull(servo.getPeriodicOutput());
    }

    [Fact]
    public void GetPeriodicOutputEncodesTheSetpointsBigEndian()
    {
        var servo = new ServoDevice(Base) { TargetPosition = 0x11223344, SpeedLimit = 0x0506, TorqueLimit = 0x0708 };
        servo.Activate();

        var f = servo.getPeriodicOutput()!;

        Assert.Equal(Base | (uint)ServoFunction.MotionControl, f._canID);
        Assert.Equal(CanFlags.ExtendedId, f._flags);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x05, 0x06, 0x07, 0x08 }, f._data);
    }

    [Fact]
    public void HomeCommandEncodesTorqueVelocityAndDirection()
    {
        var servo = new ServoDevice(Base);
        var f = servo.GetHomeCommand(0x0102, 0x0304, true);

        Assert.Equal(Base | (uint)ServoFunction.Homing, f._canID);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04, 1 }, f._data);
    }

    [Fact]
    public void ResetCommandTargetsTheSystemResetFunction()
    {
        var f = new ServoDevice(Base).GetResetCommand();
        Assert.Equal(Base | (uint)ServoFunction.SystemReset, f._canID);
        Assert.Equal(new byte[] { 1 }, f._data);
    }
}

public class ServoAddressingTests
{
    [Fact]
    public void BasesAreSpacedByOneHundredHex()
    {
        // 0x10 spacing -- what the retired enum used -- puts one drive's state
        // report on the identifier of a lower drive's FirmwareVersion reply.
        Assert.Equal(0x100u, ServoAddressing.Stride);
        Assert.Equal(0x0020000u, ServoAddressing.FromIndex(0));
        Assert.Equal(0x0020100u, ServoAddressing.FromIndex(1));
        Assert.Equal(0x0027F00u, ServoAddressing.FromIndex(ServoAddressing.Count - 1));
    }

    [Fact]
    public void OneHundredTwentyEightAddressesFitOnABus()
    {
        Assert.Equal(128, ServoAddressing.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => ServoAddressing.FromIndex(128));
        Assert.Throws<ArgumentOutOfRangeException>(() => ServoAddressing.FromIndex(-1));
    }

    [Fact]
    public void RoundTripsThroughAnIndex()
    {
        for (int i = 0; i < ServoAddressing.Count; i++)
            Assert.Equal(i, ServoAddressing.ToIndex(ServoAddressing.FromIndex(i)));

        Assert.Equal(-1, ServoAddressing.ToIndex(0x0020010));   // not a valid base
    }

    [Fact]
    public void RejectsABaseWithANonZeroLowByte()
    {
        Assert.False(ServoAddressing.IsValid(0x0020010));
        Assert.False(ServoAddressing.IsValid(0x0020001));
        Assert.False(ServoAddressing.IsValid(0x001FF00));   // below range
        Assert.False(ServoAddressing.IsValid(0x0028000));   // above range
        Assert.True(ServoAddressing.IsValid(0x0020000));
        Assert.True(ServoAddressing.IsValid(0x0027F00));
    }

    [Fact]
    public void ConstructingAServoOnAnAliasingBaseThrows()
    {
        // The enforcement half: a wrong base used to be accepted silently and then
        // showed up as two drives answering for each other on a bench.
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new ServoDevice(0x0020010));
        Assert.Contains("alias", ex.Message);

        Assert.Throws<ArgumentOutOfRangeException>(() => new ServoDevice(0x0030000));
        _ = new ServoDevice(ServoAddressing.FromIndex(7));   // valid: no throw
    }
}
