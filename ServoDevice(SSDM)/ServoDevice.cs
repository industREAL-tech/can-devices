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

        public string nickName { get; }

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
        public override CanFrame getPeriodicOutput()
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

                switch ((ServoFunction)(pFrame._canID & (uint)ServoFunction.FUNCTION_MASK))
                {
                    case ServoFunction.PeriodicReport:
                        {
                            this.ActualPosition = (int)(((UInt32)pFrame._data[3]) |
                                                ((UInt32)pFrame._data[2] << 8) |
                                                ((UInt32)pFrame._data[1] << 16) |
                                                ((UInt32)pFrame._data[0] << 24));

                            this.measuredCurrent = (ushort)((pFrame._data[4] << 8) | pFrame._data[5]);
                            this.measuredVoltage = pFrame._data[6] / 1.0f;
                            this.measuredTemperaturePcb = pFrame._data[7] / 1.0f;
                        }
                        break;

                    case ServoFunction.StatusReport:
                        {
                            ushort faultsWord = BinaryPrimitives.ReadUInt16BigEndian(pFrame._data.AsSpan(0, 2));
                            faults = (ServoFaultFlags)faultsWord;

                            //TODO: Remove it later due to it was just because of the BeerChamp legacy firmware!!!!

                            if (pFrame._data.Length < 6) return;

                            isEnabled = pFrame._data[2] != 0;
                            isHoming = pFrame._data[3] != 0;
                            isCalibrating = pFrame._data[4] != 0;
                            isHomeDone = pFrame._data[5] != 0;
                        }
                        break;

                    default: Debug.WriteLine("UNKNOWN CAN FUnction: "); break;

                }
            }catch(Exception e)
            {
                Log.Debug("Servo Device EXCEPTION", e.Message);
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