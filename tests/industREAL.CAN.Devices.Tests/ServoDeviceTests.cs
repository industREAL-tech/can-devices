using industREAL.CAN.CANGW;
using industREAL.CAN.CORE;
using Xunit;
using static HCE.CAN.Devices.ServoDevice.Types;

namespace industREAL.CAN.Devices.Tests;

public class ServoDeviceTests
{
    private const uint Base = 0x0020000;   // CanFrameSubTypes.ServoCanBaseID.Default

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
        var servo = new ServoDevice(Base, "collective");
        Assert.Equal("collective", servo.nickName);
    }

    [Fact]
    public void PeriodicReportUpdatesTheMeasuredValues()
    {
        var servo = new ServoDevice(Base);
        // position 0x00010203 big-endian, current 0x0405, voltage 6, temp 7
        servo.HandleMessage(Report(Base, ServoFunction.PeriodicReport,
                                   0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 6, 7));

        Assert.Equal(0x00010203, servo.ActualPosition);
        Assert.Equal(0x0405, servo.measuredCurrent);
        Assert.Equal(6f, servo.measuredVoltage);
        Assert.Equal(7f, servo.measuredTemperaturePcb);
    }

    [Fact]
    public void PeriodicReportMakesTheDeviceAvailable()
    {
        // Regression: liveness never updated because the base class ownership test
        // could not match an ID carrying a function code.
        var servo = new ServoDevice(Base);
        Assert.False(servo.isAvailable());

        servo.HandleMessage(Report(Base, ServoFunction.PeriodicReport,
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
    public void AShortPeriodicReportIsRejectedRatherThanMisdecoded()
    {
        // Regression: an 8-byte payload was assumed unconditionally, so a short
        // frame threw IndexOutOfRange into a catch that swallowed it.
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(Base, ServoFunction.PeriodicReport, 1, 2, 3, 4));

        Assert.Equal(0, servo.ActualPosition);
        Assert.Equal(0, servo.measuredCurrent);
        Assert.True(servo.isAvailable());   // still a frame from this device
    }

    [Fact]
    public void AFrameForAnotherServoIsIgnored()
    {
        var servo = new ServoDevice(Base);
        servo.HandleMessage(Report(0x0020010, ServoFunction.PeriodicReport,
                                   9, 9, 9, 9, 9, 9, 9, 9));

        Assert.Equal(0, servo.ActualPosition);
        Assert.False(servo.isAvailable());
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
