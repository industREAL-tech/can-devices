using industREAL.CAN.CANGW;
using industREAL.CAN.CANGW.LinearActuatorTypes;
using industREAL.CAN.CORE;
using Xunit;

namespace industREAL.CAN.Devices.Tests;

public class LinearActuatorTests
{
    // The constructor computes canBaseID as BASECANID | ((role + 1) << 8).
    private static uint BaseIdFor(uint role) => (uint)(LinearActuator.BASECANID | (byte)role + 1 << 8);

    private static CanFrame Frame(uint baseId, LinearActuatorFunction fn, params byte[] payload)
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
        Assert.IsAssignableFrom<industREAL.CAN.CORE.CanDeviceBase>(new LinearActuator(0));
    }

    [Fact]
    public void PeriodicReportDecodesFlagsCurrentPositionTemperatureAndVoltage()
    {
        var act = new LinearActuator(0);
        // flags 0x0802, current raw 0x0064 (=10.0 A), position 0x1234, temp 40, volts 24
        act.HandleMessage(Frame(BaseIdFor(0), LinearActuatorFunction.PeriodicReport,
                                0x08, 0x02, 0x00, 0x64, 0x12, 0x34, 40, 24));

        Assert.Equal(0x0802, act.Flags);
        Assert.Equal(10.0f, act.CurrentMeasured);
        Assert.Equal(0x1234, act.actualPosition);
        Assert.Equal(40f, act.Temperature);
        Assert.Equal(24f, act.Voltage);
    }

    [Fact]
    public void PeriodicReportMakesTheDeviceAvailable()
    {
        var act = new LinearActuator(2);
        Assert.False(act.isAvailable());

        act.HandleMessage(Frame(BaseIdFor(2), LinearActuatorFunction.PeriodicReport,
                                0, 0, 0, 0, 0, 0, 0, 0));

        Assert.True(act.isAvailable());
    }

    [Fact]
    public void LastSeenIsTheInheritedValueNotAShadowedField()
    {
        // Regression: a `public DateTime lastSeen` field shadowed the base property
        // (CS0108) and nothing ever assigned it, so the visible value was stuck at
        // DateTime.MinValue while the base tracked the real one.
        var act = new LinearActuator(1);
        Assert.Equal(DateTime.MinValue, act.lastSeen);

        act.HandleMessage(Frame(BaseIdFor(1), LinearActuatorFunction.PeriodicReport,
                                0, 0, 0, 0, 0, 0, 0, 0));

        Assert.NotEqual(DateTime.MinValue, act.lastSeen);
    }

    [Fact]
    public void ANonPeriodicFunctionIsNotDecodedAsAPeriodicReport()
    {
        // Regression: every routed frame was decoded as an 8-byte periodic report
        // regardless of its function code, so a MotionControl echo or a status
        // frame was silently reinterpreted as telemetry.
        var act = new LinearActuator(0);
        act.HandleMessage(Frame(BaseIdFor(0), LinearActuatorFunction.PeriodicReport,
                                0x00, 0x00, 0x00, 0x64, 0x12, 0x34, 40, 24));
        var positionAfterGoodReport = act.actualPosition;

        // A 4-byte MotionControl echo must not overwrite the telemetry.
        act.HandleMessage(Frame(BaseIdFor(0), LinearActuatorFunction.MotionControl,
                                0xAA, 0xBB, 0xCC, 0xDD));

        Assert.Equal(positionAfterGoodReport, act.actualPosition);
        Assert.Equal(40f, act.Temperature);
    }

    [Fact]
    public void AFrameForAnotherActuatorIsIgnored()
    {
        var act = new LinearActuator(0);
        act.HandleMessage(Frame(BaseIdFor(3), LinearActuatorFunction.PeriodicReport,
                                9, 9, 9, 9, 9, 9, 9, 9));

        Assert.Equal(0, act.actualPosition);
        Assert.False(act.isAvailable());
    }

    [Fact]
    public void GetPeriodicOutputIsNullUntilEnabled()
    {
        var act = new LinearActuator(0);
        Assert.Null(act.getPeriodicOutput());

        act.isEnabled = true;
        Assert.NotNull(act.getPeriodicOutput());
    }

    [Fact]
    public void GetPeriodicOutputEncodesPositionAndPositiveSpeed()
    {
        var act = new LinearActuator(0) { isEnabled = true, targetPosition = 0x1234, targetSpeed = 100 };

        var f = act.getPeriodicOutput()!;

        Assert.Equal(BaseIdFor(0) | (uint)LinearActuatorFunction.MotionControl, f._canID);
        Assert.Equal(new byte[] { 0x12, 0x34, 0x00, 100 }, f._data);
    }

    [Fact]
    public void NegativeSpeedIsRepresentableAndSignExtended()
    {
        // Regression: targetSpeed was typed `char` - an unsigned UTF-16 code unit -
        // so the documented -127..127 range could not express retraction at all,
        // and the high byte of the big-endian split was always zero.
        var act = new LinearActuator(0) { isEnabled = true, targetPosition = 0, targetSpeed = -100 };

        var f = act.getPeriodicOutput()!;

        // -100 as a big-endian 16-bit two's-complement value is 0xFF9C.
        Assert.Equal(new byte[] { 0x00, 0x00, 0xFF, 0x9C }, f._data);
    }

    [Fact]
    public void FaultFlagGettersReflectTheDecodedFlagsWord()
    {
        var act = new LinearActuator(0);
        // 0x0903 = bits 0 (Any), 1 (OT), 8 (CAN_TX) and 11 (Homeless).
        act.HandleMessage(Frame(BaseIdFor(0), LinearActuatorFunction.PeriodicReport,
                                0x09, 0x03, 0, 0, 0, 0, 0, 0));

        Assert.True(act.isAny);        // bit 0
        Assert.True(act.isOT);         // bit 1
        Assert.True(act.isCanTx);      // bit 8  -> 0x0100
        Assert.True(act.isHomeless);   // bit 11 -> 0x0800
        Assert.False(act.isStall);     // bit 5
        Assert.False(act.isEncoder);   // bit 12
    }

    [Fact]
    public void FlagsToStringNamesEveryRaisedFault()
    {
        var text = LinearActuator.FlagsToString((ushort)(LinearActuatorFaultFlags.OT | LinearActuatorFaultFlags.Stall));
        Assert.Contains("Overtemperature", text);
        Assert.Contains("Stall detected", text);
        Assert.Equal("None", LinearActuator.FlagsToString(0));
    }

    [Fact]
    public void ShortPeriodicReportLeavesTelemetryUntouched()
    {
        var act = new LinearActuator(0);
        act.HandleMessage(Frame(BaseIdFor(0), LinearActuatorFunction.PeriodicReport, 1, 2, 3));

        Assert.Equal(0, act.Flags);
        Assert.Equal(0, act.actualPosition);
        Assert.True(act.isAvailable());
    }
}
