using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // When a machine that works by itself in the background (desalinator, kit maker, breeder, grower) may draw power.
    // Such machines only use a base's SURPLUS: they rest while the base holds less than a share of what it can hold,
    // and start again a little above that. Without this, a base that makes less than its machines draw is kept
    // permanently near empty (seen on 2026-11-23: a base making about 0.25 a second with two desalinators drawing
    // 1.7 sat at 25-50 of 1500, and nothing else in it could work).
    // Things the player does by hand (healing, vending, music) are not held to this: they only keep a small reserve.
    public static class PowerRule
    {
        public const float RestBelowShare = 0.40f;     // of the base's capacity
        public const float ResumeAboveShare = 0.50f;

        // reserve: the least energy the machine leaves in any base, however small (it resumes above twice that)
        public static bool Resting(PowerRelay relay, bool wasResting, float reserve)
        {
            if (relay == null)
                return true;
            var power = relay.GetPower();
            var capacity = relay.GetMaxPower();
            var rest = Mathf.Max(reserve, capacity * RestBelowShare);
            var resume = Mathf.Max(reserve * 2f, capacity * ResumeAboveShare);
            return wasResting ? power < resume : power < rest;
        }

        // what the hover text says while it rests, e.g. "base power is under half (412/1500)"
        public static string Why(PowerRelay relay)
        {
            if (relay == null)
                return "no power";
            return $"base power is under half ({relay.GetPower():0}/{relay.GetMaxPower():0})";
        }
    }
}
