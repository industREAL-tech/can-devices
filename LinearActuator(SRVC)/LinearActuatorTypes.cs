using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace industREAL.CAN.CANGW.LinearActuatorTypes
{
    public enum CAN_MOTION_SUBID
    {
        CAN_Srv_acceleration = 0x01,
        CAN_Srv_velocity = 0x02,
        CAN_Srv_current_limit = 0x03,
        CAN_Srv_homing_current = 0x04,
        CAN_Srv_homing_dir = 0x05,
        CAN_Srv_homing_velocity = 0x06,
        CAN_Srv_pid_kp = 0x07,
        CAN_Srv_pid_ki = 0x08,
        CAN_Srv_pid_kd = 0x09,
        CAN_Srv_dir_invert = 0x0A,
        CAN_Srv_tune_step_size = 0x0B,
        CAN_Srv_tune_period = 0x0C,
        CAN_Srv_tune_offset = 0x0D,
        CAN_Srv_DoHome = 0x0E,
        CAN_Srv_DoTune = 0x0F,
        CAN_Srv_DoStore = 0x10,
        CAN_Srv_DoReset = 0x11
    }

    public enum LinearActuatorFunction : byte
    {
        PeriodicReport = 0x00,
        StatusReport = 0x01,
        MotionControl = 0x06,
        SetDeviceId = 0x04,

    }


    [Flags]
    public enum LinearActuatorFaultFlags : ushort
    {
        None = 0,
        Any = 1 << 0,  // bit 0
        OT = 1 << 1,  // bit 1
        VIN_OV = 1 << 2,  // bit 2
        VIN_UV = 1 << 3,  // bit 3
        Driver = 1 << 4,  // bit 4
        Stall = 1 << 5,  // bit 5
        Comm = 1 << 6,  // bit 6
        Neighbour = 1 << 7,  // bit 7
        CAN_TX = 1 << 8,  // bit 8
        NbComm = 1 << 9,  // bit 9
        OC = 1 << 10, // bit 10
        Homeless = 1 << 11, // bit 11
        Encoder = 1 << 12, // bit 12
        All = Any | OT | VIN_OV | VIN_UV | Driver | Stall | Comm | Neighbour |
                CAN_TX | NbComm | OC | Homeless | Encoder
    }

    internal class LinearActuatorTypes
    {
    }
}

