using HCE.CAN;
using industREAL.CAN.CORE;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace industREAL.CAN.CANGW
{
    public class SmallIO : CanDeviceBase
    {
        public SmallIO(UInt32 canId, string nickName = "") : base(canId, nickName) {
            
        }

        public CanFrame getPeriodicOutput()
        {
            return null;
        }

        public override void HandleMessage(CanFrame pFrame)
        {
            base.HandleMessage(pFrame);
        }

    }
}
