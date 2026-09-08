using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HCE.CAN.Devices.ServoDevice
{
    public class Types
    {
        /// <summary>
        /// SSDM firmware CAN function codes
        /// #define CAN_SRV_StateReport			0x00
        //#define CAN_SRV_StatusReport		0x01
        //#define CAN_SRV_Home				0x02
        //#define CAN_SRV_Stop				0x03
        //#define CAN_SRV_SetDeviceBaseID	 	0x04
        //#define CAN_SRV_Acceleration		0x05
        //#define CAN_SRV_MotionControl	   	0x06
        //#define CAN_SRV_SetCurrentPosition	0x07
        //#define CAN_SRV_FWUPD_GetInfo		0x0A
        //#define CAN_SRV_FWUPD_EraseMemory	0x0B
        //#define CAN_SRV_FWUPD_WriteMemory	0x0C
        //#define CAN_SRV_FWUPD_ReadMemory	0x0D
        //#define CAN_SRV_SysReset			0x0F
        /// </summary>
        /// <remarks>
        /// FUNCTION_MASK = 0x0F used to live here as well. It was wrong -- the
        /// function field is the low byte -- and a second copy of a value the base
        /// class already owns is a second thing to get wrong, so it is gone:
        /// CanDeviceBase.FunctionMask is the only definition.
        ///
        /// SetDeviceId = 0x04 is also gone. Protocol version 1 retired service 0x04
        /// (SetDeviceBaseID) and 0x05 (Acceleration) and never reassigned them, so
        /// the firmware ignores 0x04. Rebasing is a parameter write: ParamWrite
        /// (0x12) of parameter 0, then Store (0x13).
        /// </remarks>
        public enum ServoFunction : byte
        {
            StateReport     = 0x00,
            StatusReport    = 0x01,
            Homing          = 0x02,
            Stop            = 0x03,
            MotionControl   = 0x06,
            SetCurrentPos   = 0x07,
            EnterBootloader = 0x0E,
            SystemReset     = 0x0F,
            FirmwareVersion = 0x10,
            ParamRead       = 0x11,
            ParamWrite      = 0x12,
            Store           = 0x13,
            Ack             = 0x7F

        }

        [Flags]
        public enum ServoFaultFlags : ushort
        {
            None = 0,
            Any = 1 << 0,   // bit 0
            OT = 1 << 1,   // bit 1
            VIN_OV = 1 << 2,   // bit 2
            VIN_UV = 1 << 3,   // bit 3
            Driver = 1 << 4,   // bit 4
            Comm = 1 << 5,   // bit 5
            CAN_TX = 1 << 6,   // bit 6
            OC = 1 << 7,   // bit 7
            Encoder = 1 << 8,   // bit 8
            Uncalibrated = 1 << 9,   // bit 9
            V5V = 1 << 10,  // bit 10
            VDD = 1 << 11,  // bit 11
            CLK = 1 << 12,  // bit 12
            All = Any | OT | VIN_OV | VIN_UV | Driver | Comm | CAN_TX | OC |
                  Encoder | Uncalibrated | V5V | VDD | CLK
        }
    }
}
