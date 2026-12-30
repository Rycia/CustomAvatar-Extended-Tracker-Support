using UnityEngine;

namespace Rycia.ExtendedTracking
{
    // One history per arm. All vectors here are in the torso frame, so a
    // turn, crouch or roll of the player is not mistaken for an arm swing.
    internal sealed class ElbowEstimator
    {
        Vector3 previousAxis, previousPole;
        bool hadTracker;
        float handoff;

        internal void Reset()
        {
            previousAxis=previousPole=Vector3.zero;
            hadTracker=false;
            handoff=0;
        }

        static float Smooth(float x)
        {
            x=Mathf.Clamp01(x);
            return x*x*(3-2*x);
        }

        internal Vector3 Resolve(float sign,Vector3 axis,float reach,float upper,float lower,
            Vector3 shoulder,float width,Vector3 fingers,Vector3 fallback,bool tracked,float dt)
        {
            bool history=previousPole.sqrMagnitude>.5f && Vector3.Dot(previousAxis,axis)>-.95f && dt>0;
            if(tracked && (!history || hadTracker && handoff<=0))
            {
                previousAxis=axis;
                previousPole=fallback;
                hadTracker=true;
                handoff=0;
                return fallback;
            }
            var prior=history ? Quaternion.FromToRotation(previousAxis,axis)*previousPole : fallback;
            float along=(upper*upper-lower*lower+reach*reach)/(2*reach);
            float radius=Mathf.Sqrt(Mathf.Max(0,upper*upper-along*along));
            var center=shoulder+axis*along;
            var pole=tracked ? fallback : Estimate(sign,axis,reach,upper+lower,fingers,prior);

            // Transport last frame's bend around the new shoulder-wrist line.
            // Only swivel is filtered. Grip position and rotation stay current.
            if(!tracked || !history) handoff=0;
            else if(!hadTracker) handoff=.18f;
            if(history && (!tracked || handoff>0))
            {
                float speed=(previousAxis-axis).magnitude/dt;
                float response=tracked ? 42 : Mathf.Lerp(24,66,speed*.14f);
                float turn=Vector3.SignedAngle(prior,pole,axis);
                float limit=(tracked ? 540 : 440+240*Mathf.Clamp01(speed*.15f))*dt;
                float blend=1-Mathf.Exp(-response*dt);
                if(tracked)
                {
                    blend=Mathf.Max(blend,Mathf.Clamp01(dt/handoff));
                    handoff=Mathf.Max(0,handoff-dt);
                }
                pole=Quaternion.AngleAxis(Mathf.Clamp(turn*blend,-limit,limit),axis)*prior;
            }
            // Filtering may pull a clear solution back through the chest
            // during a fast swing. Resolve contact on the final pole.
            if(!tracked && radius>.001f && width>.03f && reach<upper+lower)
            {
                pole=ClearRibs(center,axis,radius,width,pole);
                // If the wrist passes right through the torso, the nearest
                // clear solution can jump from behind the ribs to in front.
                // Prefer a brief overlap to snapping across the whole body.
                if(history)
                {
                    float limit=720*dt;
                    float angle=Vector3.SignedAngle(prior,pole,axis);
                    if(Mathf.Abs(angle)>limit)
                        pole=Quaternion.AngleAxis(Mathf.Clamp(angle,-limit,limit),axis)*prior;
                }
            }
            previousAxis=axis;
            previousPole=Vector3.ProjectOnPlane(pole,axis).normalized;
            hadTracker=tracked;
            return previousPole;
        }

        static Vector3 Estimate(float sign,Vector3 axis,float reach,float length,Vector3 fingers,Vector3 prior)
        {
            length=Mathf.Max(.001f,length);
            float straight=Smooth((reach/length-.78f)/.21f);
            float forward=Mathf.Max(0,axis.z), back=Mathf.Max(0,-axis.z);
            float across=Smooth((-sign*axis.x-.06f)/.72f);
            float up=Mathf.Max(0,axis.y);
            var outside=Vector3.right*sign;
            // Relaxed arms hang with the elbow slightly back. A raised hand
            // opens the elbow outwards. Reach around the ribs when crossing.
            var preference=outside*(.25f+.66f*forward+back+.9f*up)
                +Vector3.down*(.08f+(.94f-.81f*straight*(1-across))*forward+.62f*across+.34f*back)
                +Vector3.forward*Mathf.Lerp(-1,.82f,across);
            // Keep the authored rear-facing hinge in a lateral T-pose.
            float lateral=Smooth((axis.x*sign-.53f)/.45f)*straight;
            preference=preference*(1-lateral)-Vector3.forward*lateral;
            var projected=Vector3.ProjectOnPlane(preference,axis);
            float confidence=Smooth(projected.magnitude/.32f);
            var pole=projected.sqrMagnitude<.00001f ? prior : projected.normalized;
            if(confidence<1)
                pole=Quaternion.AngleAxis(Vector3.SignedAngle(prior,pole,axis)*confidence,axis)*prior;

            // The attainable elbows form a circle about the reach axis. Use
            // hand direction to reduce wrist flexion, ignoring pronation and
            // supination. A straight arm has no useful swivel measurement.
            if(fingers.sqrMagnitude>.5f && straight<1)
            {
                var cue=Vector3.ProjectOnPlane(-fingers,axis);
                float agreement=Smooth((Vector3.Dot(cue,pole)+.15f)/.5f);
                float influence=agreement*Smooth(cue.magnitude/.55f)*(1-straight);
                float turn=Vector3.SignedAngle(pole,cue,axis);
                pole=Quaternion.AngleAxis(Mathf.Clamp(turn*.48f,-24,24)*influence,axis)*pole;
            }
            // Bias the finished bend towards torso-down, after the wrist cue.
            // The tangent projection fades continuously when the bend is
            // already down or when the arm hangs vertically. No angle seam
            // at shoulder height as the arm sweeps from an A to a Y.
            float zone=Smooth((sign*axis.x+.56f)/.84f)*(1-Smooth(back/.60f));
            float turnDown=Vector3.Dot(Vector3.Cross(axis,pole),Vector3.down);
            // Keep the fully extended T-pose centred. Let this extra
            // swivel reach its full strength about 45 degrees either side.
            float tPose=straight*Smooth((axis.x*sign-.71f)/.29f);
            float amount=21*zone*(1-tPose)*Smooth((axis.y+1)/.19f);
            return Quaternion.AngleAxis(amount*turnDown,axis)*pole;
        }

        // Approximate the rib cage with an ellipse sized from shoulder span.
        // Walk the feasible circle only on penetration. Prefer the nearest
        // clear direction and keep the best available pose when unreachable.
        static float Clearance(Vector3 point)
        {
            float y=Mathf.Max(0,point.y+.15f);
            float z=point.z*1.38f;
            return point.x*point.x+z*z+y*y;
        }

        static Vector3 ClearRibs(Vector3 center,Vector3 axis,float radius,float width,Vector3 pole)
        {
            center/=width;
            radius/=width;
            float score=Clearance(center+pole*radius);
            if(score>=1) return pole;
            var tangent=Vector3.Cross(axis,pole);
            float best=score, correction=0;
            for(int direction=-1;direction<=1;direction+=2)
            {
                // Successive 10 degree rotations, with interpolation at contact.
                float x=1,y=0,previous=score;
                for(int step=1;step<=9;step++)
                {
                    float next=.98480775f*x-.17364818f*y;
                    y=.17364818f*x+.98480775f*y;
                    x=next;
                    var sample=center+(pole*x+tangent*(direction*y))*radius;
                    float value=Clearance(sample);
                    float angle=step*10;
                    if(value>=1) angle-=10*(value-1)/(value-previous);
                    float quality=Mathf.Clamp01(value)-angle*.0012f;
                    if(quality>best) { best=quality; correction=angle*direction; }
                    if(value>=1) break;
                    previous=value;
                }
            }
            return Quaternion.AngleAxis(correction,axis)*pole;
        }
    }
}
