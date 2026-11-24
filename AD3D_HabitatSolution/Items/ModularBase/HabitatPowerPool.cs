#if SN
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // One power level per habitat with one PowerRelay per module. Each module's relay holds, besides the generators
    // that the game linked to it, this one extra inbound source: the generators linked to the OTHER modules of the same
    // habitat. So every module's relay reports the whole habitat's power (PowerRelay.GetPower sums its inbound sources),
    // draws from all of it (ModifyPowerFromInbound walks the same list), and the air rule (Player.CanBreathe: the
    // current sub's relay is not Offline) and the lights agree in every module. Only the game's own sources are summed,
    // never another pool, so nothing is counted twice. A module that is not finished, or not yet in a habitat, pools
    // nothing. Our module relays never link on (reach 0), so no relay chain runs through a pool; a pool reached again
    // while it is being asked (a loop nobody foresaw) answers 0.
    public class HabitatPowerPool : MonoBehaviour, IPowerInterface
    {
        public ModuleController Owner;

        private static readonly AccessTools.FieldRef<PowerRelay, List<IPowerInterface>> Inbound =
            AccessTools.FieldRefAccess<PowerRelay, List<IPowerInterface>>("inboundPowerSources");

        private static int _depth;
        private static readonly List<IPowerInterface> _scratch = new List<IPowerInterface>();

        // the game's sources of the other finished modules of the owner's habitat (a fresh list each call)
        public List<IPowerInterface> OtherSources()
        {
            var list = new List<IPowerInterface>();
            if (Owner == null || Owner.Habitat == null || !Owner.IsFinished)
                return list;
            foreach (var module in Owner.Habitat.Modules)
            {
                if (module == null || module == Owner || module.Relay == null || !module.IsFinished)
                    continue;
                OwnSources(module.Relay, list);
            }
            return list;
        }

        // the inbound sources the game linked to this relay (everything but a pool), appended to into
        public static void OwnSources(PowerRelay relay, List<IPowerInterface> into)
        {
            List<IPowerInterface> list = null;
            try
            {
                list = Inbound(relay);
            }
            catch (System.Exception)
            {
            }
            if (list == null)
                return;
            for (int i = 0; i < list.Count; i++)
            {
                var source = list[i];
                if (source == null || source is HabitatPowerPool)
                    continue;
                var unity = source as Object;
                if (!ReferenceEquals(unity, null) && unity == null)
                    continue;   // destroyed
                into.Add(source);
            }
        }

        public static List<IPowerInterface> OwnSources(PowerRelay relay)
        {
            var list = new List<IPowerInterface>();
            if (relay != null)
                OwnSources(relay, list);
            return list;
        }

        public float GetPower()
        {
            if (_depth > 0)
                return 0f;
            _depth++;
            try
            {
                float sum = 0f;
                foreach (var source in OtherSources())
                    sum += source.GetPower();
                return sum;
            }
            finally
            {
                _depth--;
            }
        }

        public float GetMaxPower()
        {
            if (_depth > 0)
                return 0f;
            _depth++;
            try
            {
                float sum = 0f;
                foreach (var source in OtherSources())
                    sum += source.GetMaxPower();
                return sum;
            }
            finally
            {
                _depth--;
            }
        }

        public bool ModifyPower(float amount, out float modified)
        {
            modified = 0f;
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                bool done = false;
                foreach (var source in OtherSources())
                {
                    done = source.ModifyPower(amount, out float part);
                    modified += part;
                    amount -= part;
                    if (done)
                        break;
                }
                return done;
            }
            finally
            {
                _depth--;
            }
        }

        public bool HasInboundPower(IPowerInterface powerInterface)
        {
            if (ReferenceEquals(powerInterface, this))
                return true;
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                foreach (var source in OtherSources())
                    if (source.HasInboundPower(powerInterface))
                        return true;
                return false;
            }
            finally
            {
                _depth--;
            }
        }

        public bool GetInboundHasSource(IPowerInterface powerInterface)
        {
            if (_depth > 0)
                return false;
            _depth++;
            try
            {
                foreach (var source in OtherSources())
                    if (source.GetInboundHasSource(powerInterface))
                        return true;
                return false;
            }
            finally
            {
                _depth--;
            }
        }

        // keep this pool in the owner's relay's inbound list (the list is not saved; AddInboundPower ignores a repeat)
        public void Attach()
        {
            if (Owner != null && Owner.Relay != null)
                Owner.Relay.AddInboundPower(this);
        }

        public void Detach()
        {
            if (Owner != null && Owner.Relay != null)
                Owner.Relay.RemoveInboundPower(this);
        }
    }
}
#endif
