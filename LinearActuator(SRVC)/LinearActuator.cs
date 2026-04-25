using industREAL.CAN.CANGW.LinearActuatorTypes;
using industREAL.CAN.CORE;
using System;
using System.Collections.Generic;
using static industREAL.CAN.CANGW.CanFrameSubTypes;

namespace industREAL.CAN.CANGW
{
    public class LinearActuator : CanDeviceBase
    {
        #region VARIABLES
        public const uint BASECANID = 0x40000;

        public  uint role;
        public float Temperature;
        public ushort Flags;
        public float Voltage;
        public float CurrentMeasured;
        public float CurrentLimit;
        public ushort actualPosition;
        public ushort targetPosition;  /* Received on UDP by external tool 0 to 32767  */
        public char targetSpeed;       /* Received on UDP by external tool -127 to 127 */
        public DateTime lastSeen;
        public bool isEnabled;
        #endregion /* VARIABLES */
        

        #region CONSTRUCTOR
        public LinearActuator(uint pRole) : base((uint)(BASECANID | (byte) pRole + 1 << 8)) 
        {
            role = pRole;
            
            //uint canId = (uint)(BASECANID | (byte)role + 1 << 8); /* +1 Due to array offset */

        }

        #endregion /* CONSTRUCTOR */

        #region PUBLIC_METHODS
        /// <summary>
        /// It creates a CAN (4byte DLC) frame updating the LinearActuators with position data and speed.
        /// </summary>
        /// <returns></returns>
        public override CanFrame getPeriodicOutput()
        {
            if (isEnabled)
            {
                //TODO: add actuator role
                CanFrame actFrame = new CanFrame(CanDLC.DLC_4);
                actFrame._flags = CanFlags.ExtendedId;
                actFrame._canID = this.canBaseID | (uint)LinearActuatorFunction.MotionControl;

                actFrame._data[0] = (byte)(targetPosition >> 8);
                actFrame._data[1] = (byte)(targetPosition & 0xFF);
                actFrame._data[2] = (byte)(targetSpeed >> 8);
                actFrame._data[3] = (byte)(targetSpeed & 0xFF);

                return actFrame;
            }
            else
            {
                return null;
            }

        }

        /// <summary>
        /// This method interprets CAN message sent by the Linear Actuator device periodically: 
        /// Byte order MSB First: FlagsH FlagsL ImonH ImonL PosH PosL Temperature Voltage 
        /// </summary>
        /// <param name="pFrame">CAN frame</param>
        public override void HandleMessage(CanFrame pFrame)
        {
            base.HandleMessage(pFrame);
            try
            {

                Flags = (ushort)(pFrame._data[0] << 8 | pFrame._data[1]);
                ushort raw = (ushort)((pFrame._data[2] << 8) | pFrame._data[3]);
                CurrentMeasured = raw / 10f;
                actualPosition = (ushort)(pFrame._data[4] << 8 | pFrame._data[5]);
                Temperature = pFrame._data[6] / 1.0f;
                Voltage = pFrame._data[7] / 1.0f;
            }
            catch (Exception e)
            {
                Log.Error("LinearActuator: Exception in CAN HandleMessage: " + e.Message);
            }
        }

        #region GETTERS_FOR_FAULTS

        public LinearActuatorFaultFlags Faults => (LinearActuatorFaultFlags)(Flags & (ushort)LinearActuatorFaultFlags.All);
        public bool isAny => (Faults & LinearActuatorFaultFlags.Any) != 0;
        public bool isOT => (Faults & LinearActuatorFaultFlags.OT) != 0;
        public bool isVinOv => (Faults & LinearActuatorFaultFlags.VIN_OV) != 0;
        public bool isVinUv => (Faults & LinearActuatorFaultFlags.VIN_UV) != 0;
        public bool isDriver => (Faults & LinearActuatorFaultFlags.Driver) != 0;
        public bool isStall => (Faults & LinearActuatorFaultFlags.Stall) != 0;
        public bool isComm => (Faults & LinearActuatorFaultFlags.Comm) != 0;
        public bool isNeighbour => (Faults & LinearActuatorFaultFlags.Neighbour) != 0;
        public bool isCanTx => (Faults & LinearActuatorFaultFlags.CAN_TX) != 0;
        public bool isNbComm => (Faults & LinearActuatorFaultFlags.NbComm) != 0;
        public bool isOC => (Faults & LinearActuatorFaultFlags.OC) != 0;
        public bool isHomeless => (Faults & LinearActuatorFaultFlags.Homeless) != 0;  // ← your example
        public bool isEncoder => (Faults & LinearActuatorFaultFlags.Encoder) != 0;    // ← your example
        #endregion GETTERS_FOR_FAULTS

        #endregion /* PUBLIC METHODS */

        #region STATIC_METHODS

        private static readonly Dictionary<LinearActuatorFaultFlags, string> Descriptions =
        new()
        {
            { LinearActuatorFaultFlags.Any,       "Any fault" },
            { LinearActuatorFaultFlags.OT,        "Overtemperature" },
            { LinearActuatorFaultFlags.VIN_OV,    "Input overvoltage" },
            { LinearActuatorFaultFlags.VIN_UV,    "Input undervoltage" },
            { LinearActuatorFaultFlags.Driver,    "Driver fault" },
            { LinearActuatorFaultFlags.Stall,     "Stall detected" },
            { LinearActuatorFaultFlags.Comm,      "Communication error" },
            { LinearActuatorFaultFlags.Neighbour, "Neighbour fault" },
            { LinearActuatorFaultFlags.CAN_TX,    "CAN TX error" },
            { LinearActuatorFaultFlags.NbComm,    "Neighbour comm error" },
            { LinearActuatorFaultFlags.OC,        "Overcurrent" },
            { LinearActuatorFaultFlags.Homeless,  "No homing" },
            { LinearActuatorFaultFlags.Encoder,   "Encoder error" }
        };

        public static string FlagsToString(ushort value)
        {
            var flags = (LinearActuatorFaultFlags)value;

            if (flags == LinearActuatorFaultFlags.None)
                return "None";

            var names = Enum.GetValues<LinearActuatorFaultFlags>()
                            .Where(f => f != LinearActuatorFaultFlags.None &&
                                        f != LinearActuatorFaultFlags.All &&
                                        flags.HasFlag(f))
                            .Select(f => Descriptions.TryGetValue(f, out var desc) ? desc : f.ToString());

            return string.Join(", ", names);
        }

        #endregion /* STATIC METHODS */
    }
}
