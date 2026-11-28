using System;
using GodGame.Sim.Math;
using GodGame.Sim.Rules;

namespace GodGame.Sim
{
    /// <summary>
    /// Wind shift v0 plumes (spec S2 12.4, 6.3, D9): active fired Wind shift casts add their directional wind inside
    /// their circle and along a widening downwind cone out to <see cref="WindShiftRules.PlumeReachMm"/> past the
    /// circle's downwind edge, fading linearly to zero so a legal cast 100 m upwind of archers bends volleys across
    /// the gap. Pure integer and fixed-point table trig; derived directly from the plan and <see cref="CastStates"/>.
    /// </summary>
    public static class WindPlumes
    {
        public static bool AnyActive(BattlePlan? plan, CastStates? casts, int tick)
        {
            if (plan == null || casts == null)
            {
                return false;
            }
            int count = System.Math.Min(plan.Casts.Count, casts.Count);
            for (int c = 0; c < count; c++)
            {
                var cast = plan.Casts[c];
                if (cast.Power.WindShift == null || casts.Status[c] != CastStatus.Fired)
                {
                    continue;
                }
                long start = (long)cast.Tick + cast.Power.WindUpTicks;
                if (tick >= start && tick < start + cast.Power.DurationTicks)
                {
                    return true;
                }
            }
            return false;
        }

        public static void WindAt(
            MapData map,
            BattlePlan? plan,
            CastStates? casts,
            int tick,
            long xMm,
            long yMm,
            out long windXMmPerS,
            out long windYMmPerS
        )
        {
            windXMmPerS = map.WindXMmPerS;
            windYMmPerS = map.WindYMmPerS;
            if (plan == null || casts == null)
            {
                return;
            }
            int count = System.Math.Min(plan.Casts.Count, casts.Count);
            for (int c = 0; c < count; c++)
            {
                var cast = plan.Casts[c];
                var ws = cast.Power.WindShift;
                if (ws == null || casts.Status[c] != CastStatus.Fired)
                {
                    continue;
                }
                long start = (long)cast.Tick + cast.Power.WindUpTicks;
                if (tick < start || tick >= start + cast.Power.DurationTicks)
                {
                    continue;
                }
                int strength = PlumeStrengthAt(cast, ws, xMm, yMm, out long uxRaw, out long uyRaw);
                if (strength <= 0)
                {
                    continue;
                }
                windXMmPerS += (strength * uxRaw) >> Fix.FractionalBits;
                windYMmPerS += (strength * uyRaw) >> Fix.FractionalBits;
            }
        }

        public static int PlumeStrengthAt(
            PlannedCast cast,
            WindShiftRules ws,
            long xMm,
            long yMm,
            out long uxRaw,
            out long uyRaw
        )
        {
            var angle = Angle.FromCentiDegrees(cast.HeadingCd);
            uxRaw = Trig.Cos(angle).Raw;
            uyRaw = Trig.Sin(angle).Raw;

            long px = xMm - cast.XMm;
            long py = yMm - cast.YMm;
            long r = cast.RadiusMm;
            long distSq = px * px + py * py;
            if (distSq <= r * r)
            {
                return ws.StrengthMmPerS;
            }
            if (ws.PlumeReachMm <= 0)
            {
                return 0;
            }

            long alongMm = (px * uxRaw + py * uyRaw) >> Fix.FractionalBits;
            if (alongMm <= 0)
            {
                return 0;
            }

            long crossMm = System.Math.Abs((px * uyRaw - py * uxRaw) >> Fix.FractionalBits);
            var halfAngle = Angle.FromCentiDegrees(ws.PlumeHalfAngleCd);
            long sinHalf = Trig.Sin(halfAngle).Raw;
            long cosHalf = System.Math.Max(1L, Trig.Cos(halfAngle).Raw);
            long coneHalfWidthMm = r + alongMm * sinHalf / cosHalf;
            if (crossMm > coneHalfWidthMm)
            {
                return 0;
            }

            long distMm = (long)IntMath.Sqrt((ulong)distSq);
            long pastEdgeMm = distMm - r;
            if (pastEdgeMm >= ws.PlumeReachMm)
            {
                return 0;
            }

            return (int)(ws.StrengthMmPerS * (ws.PlumeReachMm - pastEdgeMm) / ws.PlumeReachMm);
        }
    }
}
