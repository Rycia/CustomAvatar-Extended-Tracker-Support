using System;

namespace Rycia.ExtendedTracking
{
    // Side is measured along the positive tangent of rotation about the limb.
    public static class LimbMath
    {
        static float Clamp(float x,float min,float max) => Math.Max(min,Math.Min(max,x));
        const double Degrees=180/Math.PI;

        public static float Knee(float front,float side,float twist,bool hasRotation,float influence)
        {
            front=Math.Max(0,front);
            float radius=(float)Math.Sqrt(front*front+side*side);
            // A clearly bent leg defines a reliable pole on either side,
            // including across the midline. Only bias near-straight knees.
            float confidence=Clamp((radius-.008f)/.055f,0,1);
            float bent=Clamp((radius-.065f)/.085f,0,1);
            bent*=bent*(3-2*bent);
            float angle=(float)(Math.Atan2(side,front+.018f*(1-bent))*Degrees);
            float mix=confidence*(hasRotation?.78f+.22f*bent:1);
            float positionWeight=influence*(1+bent*(1-influence));
            // Keep the hinge facing forward even at maximal inward travel.
            return Clamp(angle*mix*positionWeight+Clamp(twist,-65,65)*(1-mix)*influence,-69,69);
        }

        public static float BendScale(float distance,float upper,float lower,float offset)
        {
            // Preserve the ankle. When the chain is already straight, create only
            // enough extra arc length for the requested transverse movement.
            float total=upper+lower;
            if (offset<=0 || total<.01f) return 1;
            float a=distance*upper/total, b=distance-a;
            double need=Math.Sqrt(a*a+offset*offset)+Math.Sqrt(b*b+offset*offset);
            return Clamp((float)(need/total),1,1.035f);
        }

        public static float Elbow(float outward,float across,float influence)
        {
            float signal=Clamp(((float)Math.Sqrt(outward*outward+across*across)-.008f)/.034f,0,1);
            float angle=(float)(Math.Atan2(across,Math.Max(0,outward)+.004f)*Degrees);
            return Clamp(angle*signal*influence,-65,65);
        }

        public static float Shoulder(float percent) => Clamp(percent*.01f,0,1);

        // Keep the proximal part of the forearm aligned with the elbow.
        // A smooth falloff also avoids a crease where hand weights begin.
        public static float TwistFraction(float distance)
        {
            float t=Clamp((distance-.14f)/.82f,0,1);
            return t*t*(3-2*t);
        }

        public static float SkinRoll(float requested,float last,float dt,int side)
        {
            // A palm-up pose can straddle the signed-angle boundary. Follow
            // the existing turn across it, choosing thumb-up on first contact.
            if (Math.Abs(requested)>155)
            {
                float sign=Math.Abs(last)>60 ? Math.Sign(last) : side==0?1:-1;
                if (requested*sign<0) requested+=sign*360;
            }
            return last+Clamp(Clamp(requested,-195,195)-last,-900*dt,900*dt);
        }

        public static float Roll(float requested,float last,float dt)
        {
            // Don't reverse a saturated forearm when noise crosses +/-180.
            if (Math.Abs(requested)>155 && Math.Abs(last)>70 && requested*last<0)
                requested=-requested;
            float limit=540*dt;
            return last+Clamp(Clamp(requested,-80,80)-last,-limit,limit);
        }
    }
}
