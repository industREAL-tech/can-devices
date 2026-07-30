using HCE.CAN;
using industREAL.CAN.CORE;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace industREAL.CAN.CANGW
{
    /// <summary>
    /// JSCAN small IO card. Placeholder: no CAN function codes, no channel model
    /// and no decoding are implemented - it only tracks liveness through the base
    /// class. Not a working driver yet.
    /// </summary>
    public class SmallIO : CanDeviceBase
    {
        public SmallIO(UInt32 canId, string nickName = "") : base(canId, nickName) {

        }

        // `override` was missing, so this hid the base virtual instead of
        // overriding it. The dispatcher only ever sees devices through
        // CanDeviceBase, so the derived version could never have been called.
        public override CanFrame? getPeriodicOutput()
        {
            return null;
        }

        public override void HandleMessage(CanFrame pFrame)
        {
            base.HandleMessage(pFrame);
        }

    }
}
