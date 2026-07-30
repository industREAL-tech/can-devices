using industREAL.CAN.CANGW.LinearActuatorTypes;

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.Metadata;
using static industREAL.CAN.CANGW.CanFrameSubTypes;
using static HCE.CAN.Devices.ServoDevice.Types;
using industREAL.CAN.CORE;

namespace industREAL.CAN.CANGW
{

    public class ServoDevice  : CanDeviceBase 
    {
        #region PROPERTIES

        public Int32 PreviousPosition;
        public Int32 ActualPosition { get; private set; }
        public Int32 TargetPosition;
        public UInt16 TorqueLimit;
        public UInt16 SpeedLimit;

        public bool  isActive;
        public float measuredTemperaturePcb { get; private set; }
        public float measuredVoltage  { get; private set; }
        public ushort measuredCurrent { get; private set; }

        // `public string nickName { get; }` used to be declared here, shadowing the
        // inherited public field (CS0108) with no setter - so the constructor's
        // nickName argument reached only the base class while the more visible
        // derived member stayed null forever. The base field is used instead.

        public bool            isEnabled { get; private set; }
        public bool            isHoming { get; private set; }
        public bool            isCalibrating{ get; private set; }

        public bool             isHomeDone { get; private set; }
        public ServoFaultFlags faults { get; private set; }


        public static readonly int defaultHomeValue = Int32.MinValue;
        #endregion PROPERTIES

        #region CONSTRUCTOR
        public ServoDevice(UInt32 canID, string nickName = " "):base(canID,nickName)
        {
            PreviousPosition = Int32.MinValue;
            
        }
        #endregion CONSTRUCTOR

        #region OVERRIDES
        public override CanFrame? getPeriodicOutput()
        {
            if (isActive)
            {
                CanFrame response = new CanFrame(CanDLC.DLC_8);

                response._canID = this.canBaseID | (byte)ServoFunction.MotionControl;
                response._flags = CanFlags.ExtendedId;
                response._data[0] = (byte)(TargetPosition >> 24);
                response._data[1] = (byte)(TargetPosition >> 16);
                response._data[2] = (byte)(TargetPosition >> 8);
                response._data[3] = (byte)(TargetPosition & 0xFF);
                response._data[4] = (byte)(SpeedLimit >> 8);
                response._data[5] = (byte)(SpeedLimit & 0xFF);
                response._data[6] = (byte)(TorqueLimit >> 8);
                response._data[7] = (byte)(TorqueLimit & 0xFF);

                return response;
            }
            else { 
                return null;
            }
        }


        public override void HandleMessage(CanFrame pFrame)
        {
            try
            {
                base.HandleMessage(pFrame);

                if (!Owns(pFrame)) return;

                var d = pFrame._data;

                switch ((ServoFunction)FunctionOf(pFrame))
                {
                    case ServoFunction.PeriodicReport:
                        {
                            // Guarded: an 8-byte report was assumed unconditionally,
                            // so a short frame threw IndexOutOfRange into the catch.
                            if (d.Length < 8)
                            {
                                Log.Warn("Servo {0:X}: periodic report is {1} bytes, expected 8",
                                         canBaseID, d.Length);
                                return;
                            }

                            this.ActualPosition = (int)(((UInt32)d[3]) |
                                                ((UInt32)d[2] << 8) |
                                                ((UInt32)d[1] << 16) |
                                                ((UInt32)d[0] << 24));

                            this.measuredCurrent = (ushort)((d[4] << 8) | d[5]);
                            this.measuredVoltage = d[6] / 1.0f;
                            this.measuredTemperaturePcb = d[7] / 1.0f;
                        }
                        break;

                    case ServoFunction.StatusReport:
                        {
                            if (d.Length < 2)
                            {
                                Log.Warn("Servo {0:X}: status report is {1} bytes, expected at least 2",
                                         canBaseID, d.Length);
                                return;
                            }

                            ushort faultsWord = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(0, 2));
                            faults = (ServoFaultFlags)faultsWord;

                            //TODO: Remove it later due to it was just because of the BeerChamp legacy firmware!!!!

                            if (d.Length < 6) return;

                            isEnabled = d[2] != 0;
                            isHoming = d[3] != 0;
                            isCalibrating = d[4] != 0;
                            isHomeDone = d[5] != 0;
                        }
                        break;

                    default:
                        Log.Debug("Servo {0:X}: unhandled function 0x{1:X}", canBaseID, FunctionOf(pFrame));
                        break;

                }
            }catch(Exception e)
            {
                // The exception used to be passed as a FORMAT ARGUMENT to a message
                // with no placeholder, so a sink calling string.Format(message, args)
                // discarded it and the real error text never reached the log.
                Log.Error(e, "Servo {0:X}: exception decoding CAN frame", canBaseID);
            }

            
        }
        #endregion OVERRIDES

        #region PUBLIC_METHODS
        public bool isActivated()
        {
            return isActive;
        }

        public void Activate()
        {
            isActive = true;
        }

        public void Deactivate()
        {
            isActive = false;
        }

        public CanFrame GetHomeCommand(uint pTorque, uint pVelocity, bool pDirection)
        {
            CanFrame commandFrame = new(CanDLC.DLC_5);
            commandFrame._channel = CanInterface.A;
            commandFrame._flags   = CanFlags.ExtendedId;
            commandFrame._canID = this.canBaseID | (uint)ServoFunction.Homing;

            commandFrame._data[0] = (byte)(pTorque >> 8);
            commandFrame._data[1] = (byte)(pTorque & 0xFF);

            commandFrame._data[2] = (byte)(pVelocity >> 8);
            commandFrame._data[3] = (byte)(pVelocity & 0xFF);

            commandFrame._data[4] = pDirection == true ? (byte)1:(byte)0;
            
            return commandFrame;
        }

        public CanFrame GetResetCommand()
        {
            CanFrame commandFrame = new(CanDLC.DLC_1);
            commandFrame._channel = CanInterface.A;
            commandFrame._flags = CanFlags.ExtendedId;
            commandFrame._canID = this.canBaseID | (uint)ServoFunction.SystemReset;

            commandFrame._data[0] = (byte)1;
            
            return commandFrame;
        }


        #endregion PUBLIC_METHODS
    }
}