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

        /// <summary>Commanded speed, -127..127.</summary>
        /// <remarks>
        /// Was typed <c>char</c> - an unsigned UTF-16 code unit - so the documented
        /// negative (retract) half of the range was unrepresentable, and the
        /// big-endian split in <see cref="getPeriodicOutput"/> always produced a
        /// zero high byte.
        /// </remarks>
        public sbyte targetSpeed;

        // `public DateTime lastSeen` used to be declared here, shadowing the base
        // class property (CS0108). Nothing ever assigned it, so the visible value
        // was permanently DateTime.MinValue while the base tracked the real one.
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
        public override CanFrame? getPeriodicOutput()
        {
            if (isEnabled)
            {
                //TODO: add actuator role
                CanFrame actFrame = new CanFrame(CanDLC.DLC_4);
                actFrame._flags = CanFlags.ExtendedId;
                actFrame._canID = this.canBaseID | (uint)LinearActuatorFunction.MotionControl;

                // Snapshot the setpoints once: they are plain fields written by the
                // application thread and read here on the dispatcher thread, so
                // reading each twice could serialise a torn command built from two
                // different updates.
                ushort position = targetPosition;
                short speed = targetSpeed;

                actFrame._data[0] = (byte)(position >> 8);
                actFrame._data[1] = (byte)(position & 0xFF);
                actFrame._data[2] = (byte)((speed >> 8) & 0xFF);
                actFrame._data[3] = (byte)(speed & 0xFF);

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

            if (!Owns(pFrame)) return;

            try
            {
                // This used to decode EVERY frame routed to the device as an 8-byte
                // periodic report, with no function-code dispatch: a StatusReport, a
                // SetDeviceId reply or an echoed 4-byte MotionControl frame was
                // silently reinterpreted as position/current/temperature, and the
                // short ones threw IndexOutOfRange into the catch below.
                switch ((LinearActuatorFunction)FunctionOf(pFrame))
                {
                    case LinearActuatorFunction.PeriodicReport:
                        DecodePeriodicReport(pFrame);
                        break;

                    default:
                        // StatusReport / MotionControl / SetDeviceId are not decoded
                        // yet; liveness has already been stamped by the base class.
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Error(e, "LinearActuator: exception decoding CAN frame");
            }
        }

        /// <summary>
        /// Byte order MSB first: FlagsH FlagsL ImonH ImonL PosH PosL Temperature Voltage
        /// </summary>
        private void DecodePeriodicReport(CanFrame pFrame)
        {
            var d = pFrame._data;
            if (d.Length < 8)
            {
                Log.Warn("LinearActuator: periodic report is {0} bytes, expected 8", d.Length);
                return;
            }

            Flags = (ushort)(d[0] << 8 | d[1]);
            ushort raw = (ushort)((d[2] << 8) | d[3]);
            CurrentMeasured = raw / 10f;
            actualPosition = (ushort)(d[4] << 8 | d[5]);
            Temperature = d[6] / 1.0f;
            Voltage = d[7] / 1.0f;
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
