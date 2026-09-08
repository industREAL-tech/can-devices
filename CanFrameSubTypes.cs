using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace industREAL.CAN.CANGW
{
    public class CanFrameSubTypes
    {
        /// <summary>
        /// Base CAN identifiers for servo drives.
        /// </summary>
        /// <remarks>
        /// This replaces the <c>ServoCanBaseID</c> enum, which was wrong twice.
        ///
        /// It stepped base IDs by 0x10. The function code is the low BYTE, so a
        /// drive based at 0x20010 transmitted its StateReport on 0x20010 -- the same
        /// identifier as the 0x20000 drive's FirmwareVersion reply -- and the drive
        /// at 0x20000, whose receive filter accepts base | 0x00..0xFF, claimed every
        /// other enum value's traffic as its own services. Put two of those drives on
        /// one bus and one of them answers for both. Bases must be 0x100-aligned;
        /// the firmware accepts 0x20000..0x27FFF with a zero low byte.
        ///
        /// It also named its members after one particular machine's axis roles. A
        /// driver library has no business knowing what a machine calls its axes: an
        /// application maps its own roles onto <see cref="FromIndex"/> and keeps its
        /// vocabulary to itself.
        /// </remarks>
        public static class ServoAddressing
        {
            /// <summary>Factory-default base, and the address of drive index 0.</summary>
            public const uint Default = 0x0020000u;

            /// <summary>Lowest base the firmware accepts.</summary>
            public const uint First = 0x0020000u;

            /// <summary>Highest usable base: 0x27FFF rounded down to the stride.</summary>
            public const uint Last = 0x0027F00u;

            /// <summary>
            /// Spacing between bases. Equal to the size of the function field, which
            /// is what makes it the minimum: anything smaller overlaps a neighbour.
            /// </summary>
            public const uint Stride = 0x100u;

            /// <summary>How many drives one bus can ADDRESS (128).</summary>
            public const int Count = (int)((Last - First) / Stride) + 1;

            /// <summary>Base address of the <paramref name="index"/>-th drive.</summary>
            /// <exception cref="ArgumentOutOfRangeException">
            /// If <paramref name="index"/> is outside 0..<see cref="Count"/>-1.
            /// </exception>
            public static uint FromIndex(int index)
            {
                if (index < 0 || index >= Count)
                    throw new ArgumentOutOfRangeException(
                        nameof(index), index,
                        $"servo index must be 0..{Count - 1} (bases 0x{First:X}..0x{Last:X} stepped by 0x{Stride:X})");

                return First + ((uint)index * Stride);
            }

            /// <summary>Index of a base address, or -1 if it is not a valid base.</summary>
            public static int ToIndex(uint baseId) =>
                IsValid(baseId) ? (int)((baseId - First) / Stride) : -1;

            /// <summary>
            /// Is this a base the firmware will accept -- in range, and with a zero
            /// low byte so it does not alias a neighbour's service frames?
            /// </summary>
            public static bool IsValid(uint baseId) =>
                baseId >= First && baseId <= Last && (baseId % Stride) == 0;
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
