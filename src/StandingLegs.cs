using UnityEngine;

namespace Rycia.ExtendedTracking
{
    // All positions in tracking space, in metres. Scene motion and the
    // avatar root's own locomotion must never advance a planted foot.
    public sealed class StandingLegs
    {
        readonly Pose[] feet=new Pose[2];
        public float Lift { get; private set; }
        Quaternion point=Quaternion.identity;
        float toeAdvance,hipRoll,twist,coordinated;
        float twistGoal,twistFilter,timeWithoutPair;
        public Quaternion Heading => hips;
        public Pose Foot(int side)
        {
            var foot=feet[side];
            return new Pose(foot.position+Vector3.up*Lift+foot.rotation*Vector3.forward*toeAdvance,
                foot.rotation*point);
        }

        // The ankle rises around the planted ball of the foot. Solve the
        // contact angle from vertical lift, then ease toward a relaxed point
        // in flight with the same slope at takeoff. Landing follows in reverse.
        public static Quaternion ToePitch(float rise,float ankle,float toe,out float free)
        {
            free=0;
            if(rise<=0 || toe<=0 || ankle<=0) return Quaternion.identity;
            double limit=System.Math.Min(.45,.70*System.Math.Atan2(toe,ankle));
            double release=toe*System.Math.Sin(limit)+ankle*(System.Math.Cos(limit)-1);
            double slope=toe*System.Math.Cos(limit)-ankle*System.Math.Sin(limit);
            double angle=rise<=release
                ? System.Math.Asin((rise+ankle)/System.Math.Sqrt((double)toe*toe+(double)ankle*ankle))-System.Math.Atan2(ankle,toe)
                : limit+.27*(1-System.Math.Exp((release-rise)/(.27*slope)));
            free=Ease((rise-(float)release)/(.7f*toe));
            return Quaternion.AngleAxis((float)(angle*180/System.Math.PI),Vector3.right);
        }

        float PointFeet(float ankle,float toe)
        {
            point=ToePitch(Lift,ankle,toe,out float free);
            var contact=new Vector3(0,-ankle,toe);
            // After toe-off the ankle can relax back underneath the hip.
            toeAdvance=(contact.z-(point*contact).z)*(1-free);
            return free;
        }

        public Pose Hips { get; private set; }
        public Quaternion Torso { get; private set; }
        public float CounterRoll { get; private set; }
        public bool Active { get; private set; }
        public float Drop { get; private set; }
        Vector3 center,goal,previousEyes,leanDirection;
        Quaternion facing,turn,hips,previousLook;
        int first;
        float progress,waiting,held,stepTime;
        bool stepping,following,catchingUp;

        Vector3 lastLeft,lastRight,relativeLeft,relativeRight;
        float quiet,glance,load,coherent;
        bool sampledHands,watching;
        Quaternion neutral;

        // Hands never steer the stance. A sustained paired rotation can
        // turn only the upper body, leaving foot placement under head control.
        // Require both the hand span and its midpoint to turn around the body.
        // Single cuts, lateral double cuts and crossed hands fail this test.
        float UpperTwist(Quaternion headYaw,Vector3 pivot,Vector3? left,Vector3? right,float length,float dt)
        {
            float target=0;
            bool pair=false;
            if(sampledHands && left.HasValue && right.HasValue && dt>0)
            {
                var l=left.Value;
                var r=right.Value;
                var span=r-l;
                var mid=(l+r)*.5f-pivot;
                var across=Vector3.ProjectOnPlane(span,Vector3.up);
                var front=Vector3.ProjectOnPlane(mid,Vector3.up);
                float width=across.magnitude;
                float radius=front.magnitude;
                float speed=Mathf.Max(Vector3.Distance(l,lastLeft),Vector3.Distance(r,lastRight))/dt;
                if(width>.15f*length && width<1.15f*length && radius>.16f*length && radius<.85f*length &&
                    Mathf.Abs(span.y)<.29f*length && mid.y<-.11f*length && mid.y>-.92f*length &&
                    speed<length*3.3f && Mathf.Abs((lastRight-lastLeft).magnitude-span.magnitude)<length*.52f*dt &&
                    Mathf.Abs((l.y+r.y)-(lastLeft.y+lastRight.y))<length*1.1f*dt)
                {
                    float a=Vector3.SignedAngle(hips*Vector3.right,across,Vector3.up);
                    float b=Vector3.SignedAngle(hips*Vector3.forward,front,Vector3.up);
                    float mismatch=Mathf.Abs(a-b);
                    pair=mismatch<32 && Mathf.Abs(a)<110 && Mathf.Abs(b)<110;
                    if(pair)
                    {
                        // Don't double count an ongoing whole-body turn.
                        float heading=Vector3.SignedAngle(hips*Vector3.forward,headYaw*Vector3.forward,Vector3.up);
                        float yaw=(a+b)*.5f;
                        float extra=yaw-Mathf.Clamp(heading,System.Math.Min(0,yaw),Mathf.Max(0,yaw));
                        float both=a*b>0 ? System.Math.Min(Mathf.Abs(a),Mathf.Abs(b)) : 0;
                        target=Mathf.Clamp(extra*.9f,-64,64)*Ease((32-mismatch)/17)*Ease((both-4)/13);
                    }
                }
            }
            // Require sustained evidence to begin a twist. Once established,
            // tolerate a brief loss of hand geometry or a noisy speed sample
            // without restarting the entire acquisition ramp.
            if(pair)
            {
                timeWithoutPair=0;
                coordinated=Mathf.Clamp(coordinated+dt,0,.14f);
                twistGoal=target*Ease((coordinated-.055f)/.075f);
            }
            else
            {
                timeWithoutPair+=dt;
                if(timeWithoutPair>(coordinated<.13f ? .032f : .07f))
                {
                    coordinated=0;
                    twistGoal=0;
                }
            }
            // Two low-pass stages ease both the onset and the return. Bound
            // the intermediate signal so a reacquisition cannot whip the chest.
            float response=1-Mathf.Exp(-42*dt);
            twistFilter=Mathf.MoveTowards(twistFilter,Mathf.Lerp(twistFilter,twistGoal,response),315*dt);
            twist=Mathf.Lerp(twist,twistFilter,response);
            return twist;
        }

        // Hands can confirm a glance, never supply a heading. Latch the
        // last quiet stance across cuts so a swing cannot end a glance.
        Quaternion BodyYaw(Quaternion gaze,Vector3 eyes,Vector3? left,Vector3? right,float length,float dt)
        {
            bool paired=left.HasValue && right.HasValue;
            bool stable=false;
            Vector3 across=Vector3.zero;
            if(paired)
            {
                var l=left.Value;
                var r=right.Value;
                across=Vector3.ProjectOnPlane(r-l,Vector3.up);
                float travel=length*.55f*dt;
                stable=sampledHands && Vector3.Distance(l,lastLeft)<travel && Vector3.Distance(r,lastRight)<travel &&
                    l.y<eyes.y-.12f*length && r.y<eyes.y-.12f*length &&
                    Mathf.Abs(l.y-r.y)<.35f*length && across.magnitude>.25f*length && across.magnitude<1.1f*length;
                // A coordinated turn leaves the pair nearly stationary in
                // the yaw frame even when it moves quickly in the room.
                var localL=Quaternion.Inverse(gaze)*(l-eyes);
                var localR=Quaternion.Inverse(gaze)*(r-eyes);
                coherent=sampledHands && localR.x-localL.x>.25f*length &&
                    Vector3.Distance(localL,relativeLeft)<travel && Vector3.Distance(localR,relativeRight)<travel
                    ? coherent+dt : 0;
                relativeLeft=localL;
                relativeRight=localR;
                lastLeft=l;
                lastRight=r;
            }
            sampledHands=paired;
            quiet=stable ? quiet+dt : 0;
            if(!watching)
            {
                if(quiet>.16f && !stepping && Quaternion.Angle(facing,gaze)<6 &&
                    Vector3.Dot(across.normalized,facing*Vector3.right)>.96f)
                {
                    neutral=gaze;
                    watching=true;
                }
            }
            if(watching)
            {
                float angle=Quaternion.Angle(neutral,gaze);
                bool aligned=(quiet>.1f || coherent>.1f) && Vector3.Dot(across.normalized,gaze*Vector3.right)>.977f;
                if(!paired || angle>76 || (angle>14 && aligned) || (angle<6 && !stable))
                    watching=false;
            }
            if(!watching && glance<=0) return gaze;
            float limit=Mathf.Clamp01((76-Quaternion.Angle(neutral,gaze))/26);
            glance=Mathf.MoveTowards(glance,watching ? .75f*limit : 0,dt*5);
            return Quaternion.Slerp(gaze,neutral,glance);
        }

        static float Ease(float t)
        {
            t=Mathf.Clamp01(t);
            return t*t*(3-2*t);
        }

        // Integrate time in the same direction. A brief dodge, reversal or
        // return to neutral should not prime the next movement for a step.
        bool HeldLean(Vector3 shift,float length,float dt)
        {
            float distance=shift.magnitude/length;
            if(distance<.045f || Vector3.Dot(shift.normalized,leanDirection)<.7f)
            {
                held=0;
                catchingUp=false;
                leanDirection=shift.normalized;
            }
            if(distance<.045f) return false;
            if(catchingUp) return true;
            float delay=.15f+6.5f*Mathf.Exp(-5.5f*distance);
            held+=dt/delay;
            catchingUp=held>=1;
            return catchingUp;
        }

        public void Reset() => Active=false;

        static Pose Plant(Vector3 point,Quaternion yaw,int side,float width) =>
            new Pose(point+yaw*Vector3.right*(side==0?-width:width),yaw);

        public void Update(Vector3 eyes,Quaternion look,float height,float length,float hipWidth,
            float ankle,float lead,float dt,Vector3? left=null,Vector3? right=null,float toeReach=0,float hipShift=50)
        {
            var gaze=Vector3.ProjectOnPlane(look*Vector3.forward,Vector3.up);
            var yaw=gaze.sqrMagnitude>.08f ? Quaternion.LookRotation(gaze,Vector3.up) :
                (Active ? facing : Quaternion.identity);
            var ground=Vector3.ProjectOnPlane(eyes,Vector3.up);
            var anchor=ground-yaw*Vector3.forward*lead;
            float width=Mathf.Max(hipWidth*1.08f,length*.155f);
            // Some drag utilities silently jump all poses instead of emitting
            // an origin event. Use frame displacement, never accumulated lean.
            bool jump=Active && (Vector3.Distance(ground,previousEyes)>.048f+3.5f*dt ||
                Quaternion.Angle(look,previousLook)>35+750*dt);
            var movement=ground-previousEyes;
            previousEyes=ground;
            previousLook=look;
            if(!Active || jump || Vector3.Distance(anchor,center)>1.6f*length)
            {
                Active=true;
                stepping=following=catchingUp=false;
                waiting=held=0;
                leanDirection=Vector3.zero;
                quiet=glance=load=CounterRoll=coherent=Lift=0;
                hipRoll=twist=coordinated=0;
                twistGoal=twistFilter=timeWithoutPair=0;
                sampledHands=watching=false;
                neutral=hips=facing=yaw;
                center=anchor;
                Drop=Mathf.Max(0,height-eyes.y-.012f);
                for(int i=0;i<2;i++) feet[i]=Plant(center,facing,i,width);
            }

            float chestTurn=UpperTwist(yaw,eyes-hips*Vector3.forward*lead,left,right,length,dt);
            var headYaw=yaw;
            yaw=BodyYaw(headYaw,eyes,left,right,length,dt);
            // Only eye height above the standing reference contributes to
            // lift. Smooth out the first few centimetres of normal head bob.
            float rise=Mathf.Max(0,eyes.y-height);
            // Match both height and velocity at the end of the bob zone
            // so the ankle does not flick through the first part of a rise.
            float tRise=Mathf.Clamp01((rise/height-.01f)/.038f);
            bool raised=Lift>0;
            Lift=tRise>=1 ? rise : height*tRise*tRise*(.106f-.058f*tRise);
            float airborne=PointFeet(ankle,toeReach>0 ? toeReach : .19f*length);
            if(raised && airborne>0 && !jump)
            {
                center+=movement*airborne;
                if(stepping) goal+=movement*airborne;
            }
            if(!stepping && airborne>0)
            {
                // A floating player can turn and translate without marching.
                facing=Quaternion.Slerp(facing,yaw,airborne*(1-Mathf.Exp(-15*dt)));
                for(int i=0;i<2;i++) feet[i]=Plant(center,facing,i,width);
                waiting=held=0;
                following=catchingUp=false;
            }
            else if(!stepping)
            {
                float delta=Vector3.SignedAngle(facing*Vector3.forward,yaw*Vector3.forward,Vector3.up);
                bool rotate=Mathf.Abs(delta)>(following?8:32);
                if(!rotate) following=false;
                waiting=rotate ? waiting+dt : 0;
                var shift=ground-facing*Vector3.forward*lead-center;
                // A deep dodge may already be reversing as the timer
                // expires. Do not commit a stride away from the player.
                if(Vector3.Dot(movement,shift.normalized)<-length*.48f*dt)
                {
                    held=0;
                    catchingUp=false;
                }
                bool relocate=HeldLean(shift,length,dt);
                // Ignore a passing glance. Once turning, finish the last few
                // degrees of the pivot even inside the initial dead zone.
                if(relocate || waiting>=(following || Mathf.Abs(delta)>46 ? .001f : .09f))
                {
                    following=rotate;
                    turn=rotate ? facing*Quaternion.AngleAxis(Mathf.Clamp(delta,-58,58),Vector3.up) : facing;
                    // Divide the whole correction over even strides. A fixed
                    // stride can leave a short remainder inside the dead zone.
                    float strides=Mathf.Max(1,(float)System.Math.Ceiling(shift.magnitude/(length*.27f)));
                    var offset=relocate ? shift/strides : Vector3.zero;
                    goal=center+offset;
                    first=(relocate ? Vector3.Dot(offset,Quaternion.Slerp(facing,turn,.5f)*Vector3.right) : delta)>0 ? 1 : 0;
                    stepTime=rotate ? .135f : Mathf.Lerp(.12f,.175f,offset.magnitude/(length*.24f));
                    stepping=true;
                    // Shift onto the supporting leg before lifting the lead
                    // foot. No extra delay for a quick pivot.
                    progress=relocate && !rotate ? -.30f : 0;
                    waiting=0;
                }
            }
            if(stepping)
            {
                // Speed up the stepping cadence during spins. A fixed cadence
                // can leave the hips facing backwards during a fast turn.
                var current=Quaternion.Slerp(feet[0].rotation,feet[1].rotation,.5f);
                float lag=Quaternion.Angle(current,yaw);
                progress+=dt*Mathf.Lerp(1/stepTime,1/.043f,(lag-38)/43);
                for(int i=0;i<2;i++)
                {
                    float t=Mathf.Clamp01(progress-(i==first?0:1));
                    float blend=Ease(t);
                    var start=Plant(center,facing,i,width);
                    var end=Plant(goal,turn,i,width);
                    float stride=Vector3.Distance(start.position,end.position);
                    var lift=Vector3.up*(Mathf.Clamp(stride*.22f,0,length*.045f)*4*blend*(1-blend));
                    var rotation=Quaternion.Slerp(facing,turn,blend);
                    // Roll through toe-off and heel contact only on a real
                    // stride. Reverse the contact sequence when backing up.
                    float travel=Vector3.Dot(goal-center,rotation*Vector3.forward);
                    float roll=Mathf.Clamp01(((goal-center).magnitude/length-.10f)/.14f);
                    roll*=Mathf.Clamp(travel/(.16f*length),-1,1);
                    float pitch=roll*96*blend*(1-blend)*(1-2*blend);
                    var tilt=Quaternion.AngleAxis(pitch,Vector3.right);
                    float toe=toeReach>0 ? toeReach : .19f*length;
                    var contact=new Vector3(0,-ankle,pitch>0 ? toe : -.075f*length);
                    var pivot=rotation*(contact-tilt*contact);
                    feet[i]=new Pose(start.position+(end.position-start.position)*blend+lift+pivot,rotation*tilt);
                }
                if(progress>=2)
                {
                    center=goal;
                    facing=turn;
                    stepping=false;
                }
            }

            // Drive the hips continuously, independent of the two footfall
            // curves. Dampen small glances and limit twist over planted feet.
            float phase=stepping ? Mathf.Clamp01(progress*.5f) : 0;
            var baseYaw=stepping ? Quaternion.Slerp(facing,turn,phase) : facing;
            // Measure the small head-motion taper from the hips, not
            // the moving feet. Otherwise a slow pivot briefly reverses.
            float error=Quaternion.Angle(hips,yaw);
            var aim=Quaternion.Slerp(hips,yaw,Mathf.Clamp01(error/5));
            aim=Quaternion.RotateTowards(baseYaw,aim,38);
            hips=Quaternion.Slerp(hips,aim,1-Mathf.Exp(-15*dt));
            var forward=hips*Vector3.forward;
            var mid=stepping ? center+(goal-center)*(phase*phase*(3-2*phase)) : center;
            Drop=Mathf.Lerp(Drop,Mathf.Max(0,height-eyes.y-.012f),1-Mathf.Exp(-32*dt));
            var sway=Vector3.ClampMagnitude((ground-forward*lead-mid)*.46f,length*.28f);
            // Transfer to the new support foot between steps. Keep this
            // subtle in a pivot and avoid a lateral pulse on fast spins.
            float bias=0;
            if(stepping)
            {
                float travel=Mathf.Clamp01((goal-center).magnitude/(length*.22f));
                float weight=Ease((progress+.30f)/.5f)-2*Ease((progress-.35f)/.85f)+Ease((progress-1.3f)/.7f);
                bias=(first==0 ? 1 : -1)*weight*length*Mathf.Lerp(.004f,.022f,travel);
            }
            load=Mathf.Lerp(load,bias,1-Mathf.Exp(-40*dt));
            var lateral=hips*Vector3.right;
            var seat=mid+sway+lateral*load-forward*Mathf.Clamp(.45f*Drop,0,.29f*length);
            // Keep the shoulders a little more level on lateral dodges.
            float balance=Vector3.Dot(sway,lateral)+load;
            CounterRoll=Mathf.Lerp(CounterRoll,Mathf.Clamp(balance/length*18,-3.5f,3.5f),1-Mathf.Exp(-18*dt));
            Torso=Quaternion.Slerp(hips,headYaw,.20f)*Quaternion.AngleAxis(chestTurn,Vector3.up);
            float support=(1-airborne)*(1-Ease(Drop/(length*.68f)));
            float desiredRoll=Mathf.Clamp(balance/length*45,-8,8)*support*Mathf.Clamp01(hipShift*.01f);
            hipRoll=Mathf.Lerp(hipRoll,desiredRoll,1-Mathf.Exp(-16*dt));
            var pelvis=hips*Quaternion.AngleAxis(hipRoll,Vector3.forward);
            // Keep both ankles reachable, including the far leg in a dodge.
            float reach=length*.996f;
            // Let the resting knee bend straighten on tiptoe, up to the
            // measured bone length. Never stretch the ankle to reach the floor.
            float available=System.Math.Min(length*length,reach*reach+toeAdvance*toeAdvance);
            float y=ankle+Mathf.Max(.30f*length,reach-Drop);
            for(int i=0;i<2;i++)
            {
                var joint=seat+pelvis*Vector3.right*(i==0?-hipWidth:hipWidth);
                var foot=Foot(i).position;
                float d2=Vector3.ProjectOnPlane(joint-foot,Vector3.up).sqrMagnitude;
                y=System.Math.Min(y,ankle+foot.y-Lift-joint.y+Mathf.Sqrt(Mathf.Max(0,available-d2)));
            }
            Hips=new Pose(seat+Vector3.up*(y+Lift),pelvis);
        }
    }
}
