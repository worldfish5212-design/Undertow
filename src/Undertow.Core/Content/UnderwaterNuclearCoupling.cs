using System;

namespace Undertow.Content
{
    // Game balance in hull fractions. Anchor at 150 so rounding a coefficient
    // cannot move a boundary by a fraction of a metre.
    internal struct UnderwaterNuclearCoupling
    {
        internal float Crush, Cripple, Outer, Loss, Breach, Water;
        internal bool Broach;

        // Match Missile.CheckExclusionZone. Stock also uses Shockwave for
        // conventional effects over 200 kg, including the 0.011 kt demolition bomb.
        internal const float StockThresholdKg = 100000f;
        internal static bool StockNuclear(float kt)
        {
            return kt > StockThresholdKg / 1000000f && !float.IsInfinity(kt);
        }

        internal static bool Applies(float depth, bool underwaterWeapon)
        {
            return !underwaterWeapon && depth >= 15f;
        }

        internal static float AirFactor(float height)
        {
            if (height <= 15) return 1;
            if (!(height < 150)) return 0;
            double tail = Math.Exp(-135.0 / 25);
            return (float)((Math.Exp((15.0 - height) / 25) - tail) / (1 - tail));
        }

        internal static UnderwaterNuclearCoupling Evaluate(float kt, float height, float distance, bool heavy)
        {
            var hit = new UnderwaterNuclearCoupling();
            if (!(kt > 0) || float.IsInfinity(kt) || !(distance >= 0)) return hit;
            float scale = (float)Math.Pow(kt * AirFactor(height) / 150.0, 1.0 / 3);
            hit.Crush = scale * (heavy ? 280 : 400);
            hit.Cripple = scale * (heavy ? 600 : 850);
            hit.Outer = scale * (heavy ? 950 : 1300);
            if (distance >= hit.Outer) return hit;
            if (distance <= hit.Crush) hit.Loss = 1;
            else if (distance <= hit.Cripple)
            {
                float t = (hit.Cripple - distance) / (hit.Cripple - hit.Crush);
                hit.Loss = heavy ? .30f + .35f*t*t : .40f + .35f*t;
                hit.Broach = true;
            }
            else
            {
                float t = (hit.Outer - distance) / (hit.Outer - hit.Cripple);
                hit.Loss = heavy ? .30f*t : .40f*t;
            }
            hit.Breach = hit.Loss * (hit.Broach ? .85f : .45f);
            hit.Water = hit.Loss * (hit.Broach ? .32f : .10f);
            return hit;
        }
    }
}
