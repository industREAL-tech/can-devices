using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace industREAL.CAN.CANGW
{
    public class CanFrameSubTypes
    {
        public enum ServoCanBaseID : uint
        {
            Default = 0x0020000,
            Collective = 0x0020010,
            CyclicX = 0x0020020,
            CyclicY = 0x0020030,
            Rudder = 0x0020040,
            Throttle = 0x0020050,
            Auxilary = 0x0020060
        }
        public enum CAN_DEVICE_MASK
        {
            CAN_MASK_DEVICE_TYPE = 0x00F0000,
            CAN_MASK_DEVICE_SERVOSUB = 0x00F00F0,
            CAN_MASK_DEVICE_SUBTYPE = 0x0000F00
        }

        public enum CAN_DEVICETYPES : uint
        {
            SERVO = 0x0020000,
            KEYPAD = 0x0050000,
            MOTION = 0x0040000,
            UNDEFINED = 0,
        }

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

        public enum CAN_MOTION_ID
        {
            A = 0x0100,
            B = 0x0200,
            C = 0x0300,
            D = 0x0400,
            E = 0x0500,
            F = 0x0600
        }

        public enum CAN_KEYTYPE
        {
            CENTER = 0x200,
            MAIN = 0x100
        }

        public enum KEYPAD_CANID : uint
        {
            CENTER = (uint)(CAN_DEVICETYPES.KEYPAD | CAN_KEYTYPE.CENTER),
            MAIN   = (uint)(CAN_DEVICETYPES.KEYPAD | CAN_KEYTYPE.MAIN)
        }

    }
}
