using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace AD3D_EnergySolution.Runtime
{
    public class GenericPowerController: MonoBehaviour, IHandTarget
    {
        public bool IsEnabled = true;

        public PowerSource powerSource;
        [AssertNotNull]
        public PowerRelay powerRelay;

        private Constructable _constructable;
        public Constructable Constructable => _constructable ??= gameObject.GetComponent<Constructable>();

        public int MaxPowerAllowed = 750;
        public float MinDepth = -5f;
        public float MaxDepth = 50f;
        public bool IsSunSusceptible = true;
        public float CurrentEmitRate = 0.25f;
        public float CurrentEmitIntervalSec = 2.0f;
        private float biomeSunlightScale = 1f;

        public LubricantStorageController lubricantStorageController;
        private LubricantWarning _lubricantWarning;
        private bool? _hadLubricant;

        // With a lubricant container the generator only produces while it has lubricant
        public bool HasLubricant => lubricantStorageController == null || lubricantStorageController.LubricantAmount > 0f;

        protected string Id => gameObject.GetComponent<PrefabIdentifier>()?.Id;

        // Linear interp on world-space Y between MinDepth (0%) and MaxDepth (100%).
        // Works for both directions: Wind/Solar use MaxDepth > MinDepth (high = strong);
        // Deep Engine uses MaxDepth < MinDepth (deep = strong).
        private float GetDepthScalar()
        {
            var range = MaxDepth - MinDepth;
            if (Mathf.Approximately(range, 0f))
                return 0f;
            return Mathf.Clamp01((gameObject.transform.position.y - MinDepth) / range);
        }

        // The game's light scalar is intensity x colour x 1.2 - 0.15, which tops out near 0.9 at noon and never
        // reaches 1. SunPeak is that noon value, so full sun reads as 100%.
        public float SunPeak = 0.89f;

        // Extra output for building above sea level: nothing at the surface, rising evenly to AltitudeBonus
        // (0.1 = +10%) at AltitudeBonusHeight metres and staying there above it. Off by default (Deep Engine).
        public float AltitudeBonus = 0f;
        public float AltitudeBonusHeight = 15f;

        private float GetSunScalar() =>
            Mathf.Clamp01(DayNightCycle.main.GetLocalLightScalar() / Mathf.Max(SunPeak, 0.01f)) * this.biomeSunlightScale;

        protected float GetAltitudeBonus()
        {
            if (AltitudeBonus <= 0f || AltitudeBonusHeight <= 0f)
                return 0f;
            return AltitudeBonus * Mathf.Clamp01(gameObject.transform.position.y / AltitudeBonusHeight);
        }

        protected bool IsAltitudeBonusMaxed => AltitudeBonus > 0f && GetAltitudeBonus() >= AltitudeBonus - 0.0005f;

        protected virtual float GetRechargeScalar()
        {
            var scalar = GetDepthScalar() * (1f + GetAltitudeBonus());
            return IsSunSusceptible ? scalar * GetSunScalar() : scalar;
        }

        public virtual void Start()
        {
            powerRelay = gameObject.GetComponent<PowerRelay>();
            powerSource = gameObject.GetComponent<PowerSource>();

            powerSource.maxPower = MaxPowerAllowed;

            lubricantStorageController = gameObject.GetAllComponentsInChildren<LubricantStorageController>().FirstOrDefault();
            if (lubricantStorageController != null)
                _lubricantWarning = gameObject.AddComponent<LubricantWarning>();

            // On unless the player switched it off
            var id = Id;
            IsEnabled = string.IsNullOrEmpty(id) || Plugin.ModData.SwitchedOff == null || !Plugin.ModData.SwitchedOff.Contains(id);
            OnEnabledChanged();

            InvokeRepeating("EmitEnergy", 0, CurrentEmitIntervalSec);
        }

        public virtual void EmitEnergy()
        {
            try
            {
                UpdateLubricantWarning();

                // An empty generator stops producing but stays switched on, so it restarts as soon as it is refilled
                if (IsEnabled && Constructable.constructed && HasLubricant)
                {
                    var rate = CurrentEmitRate * GetRechargeScalar();
                    powerRelay.ModifyPower(rate, out float num);

                    lubricantStorageController?.SetLubricantAmount(-0.0001f);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"Error Emitting {gameObject.name} {ex.Message}");
            }
        }

        // The light blinks while it is empty; the on-screen warning only when a generator runs dry, not at load
        protected void UpdateLubricantWarning()
        {
            var hasLubricant = HasLubricant;
            if (_lubricantWarning != null)
                _lubricantWarning.Active = !hasLubricant && Constructable.constructed;

            if (_hadLubricant == true && !hasLubricant && IsEnabled)
                ErrorMessage.AddWarning($"{Language.main.Get(CraftData.GetTechType(gameObject).AsString())} is out of lubricant");
            _hadLubricant = hasLubricant;
        }

        public virtual void OnHandHover(GUIHand hand)
        {
            if (!this.gameObject.GetComponent<Constructable>().constructed)
                return;

            var text = "";
            if (IsEnabled)
            {
                var recharge = this.GetRechargeScalar();
                var power = Mathf.RoundToInt(this.powerSource.GetPower());
                var maxPower = Mathf.RoundToInt(this.powerSource.GetMaxPower());
                text = HasLubricant ? $"Efficiency: {recharge:P0}" : "OUT OF LUBRICANT";
                if (HasLubricant && AltitudeBonus > 0f)
                {
                    var bonus = GetAltitudeBonus();
                    if (IsAltitudeBonusMaxed)
                        text += $"\nMax altitude bonus reached (+{AltitudeBonus:P0})";
                    else if (bonus > 0f)
                        text += $"\nAltitude bonus: +{bonus:P0} (max +{AltitudeBonus:P0} at {AltitudeBonusHeight:0} m)";
                }
                text += $"\n Charge: {power}/{maxPower} kW";

                if (lubricantStorageController != null)
                    text += $"\nLubricant: {lubricantStorageController.LubricantAmount:P}";

            }else
            {
                text = "Power Off";
            }

            HandReticle.main.SetText(HandReticle.TextType.Hand, text, false);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, string.Empty, false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public virtual void OnHandClick(GUIHand hand)
        {
            StartNStop();
        }

        public virtual void StartNStop()
        {
            IsEnabled = !IsEnabled;

            var id = Id;
            if (!string.IsNullOrEmpty(id))
            {
                Plugin.ModData.SwitchedOff ??= new HashSet<string>();
                if (IsEnabled)
                    Plugin.ModData.SwitchedOff.Remove(id);
                else
                    Plugin.ModData.SwitchedOff.Add(id);
            }

            OnEnabledChanged();
        }

        // Syncs visuals (animations, screens) with IsEnabled
        protected virtual void OnEnabledChanged() { }
    }
}
