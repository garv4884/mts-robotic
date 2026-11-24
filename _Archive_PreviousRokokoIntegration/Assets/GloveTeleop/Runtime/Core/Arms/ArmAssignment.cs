using System;
using System.Collections.Generic;

namespace GloveTeleop
{
    // which instrument arm each hand drives. any number of arms, a hand never shares an arm.
    public sealed class ArmAssignment
    {
        readonly List<string> instruments = new List<string>();
        string left;
        string right;

        public string Left => left;
        public string Right => right;
        public IList<string> Instruments => instruments;

        public static HandSide Other(HandSide side) => side == HandSide.Left ? HandSide.Right : HandSide.Left;

        public string Get(HandSide side) => side == HandSide.Left ? left : right;

        void Set(HandSide side, string id)
        {
            if (side == HandSide.Left) left = id;
            else right = id;
        }

        public void SetInstruments(IList<string> ids, string preferredLeft, string preferredRight)
        {
            instruments.Clear();
            if (ids != null)
            {
                foreach (string id in ids)
                {
                    if (!string.IsNullOrEmpty(id) && IndexOf(id) < 0) instruments.Add(id);
                }
            }

            left = Canonical(left);
            right = Canonical(right);
            if (left != null && Same(left, right)) left = null;
            if (right == null) right = Pick(preferredRight, left);
            if (left == null) left = Pick(preferredLeft, right);
        }

        public bool Cycle(HandSide side)
        {
            int count = instruments.Count;
            if (count == 0) return false;
            string current = Get(side);
            string other = Get(Other(side));
            int start = current == null ? -1 : IndexOf(current);
            for (int k = 1; k <= count; k++)
            {
                string candidate = instruments[((start + k) % count + count) % count];
                if (Same(candidate, other) || Same(candidate, current)) continue;
                Set(side, candidate);
                return true;
            }
            return false;
        }

        public void Swap()
        {
            string t = left;
            left = right;
            right = t;
        }

        // assigning the other hand's arm swaps the two hands
        public bool Assign(HandSide side, string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                Set(side, null);
                return true;
            }
            string canonical = Canonical(id);
            if (canonical == null) return false;
            string current = Get(side);
            if (Same(canonical, Get(Other(side)))) Set(Other(side), current);
            Set(side, canonical);
            return true;
        }

        string Pick(string preferred, string exclude)
        {
            string p = Canonical(preferred);
            if (p != null && !Same(p, exclude)) return p;
            foreach (string id in instruments)
            {
                if (!Same(id, exclude)) return id;
            }
            return null;
        }

        string Canonical(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int i = IndexOf(id);
            return i < 0 ? null : instruments[i];
        }

        int IndexOf(string id)
        {
            for (int i = 0; i < instruments.Count; i++)
            {
                if (string.Equals(instruments[i], id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        static bool Same(string a, string b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
