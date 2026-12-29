using System;
using UnityEngine;
using Rycia.ExtendedTracking;

public static class CalibrationTests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    public static void Run()
    {
        for (int j=-12;j<=12;j++)
        {
            float offset=j*.01f;
            Check(Mathf.Abs(Sample.EyeHeight(1.56f+offset,1.56f+offset,.08f+offset,.08f+offset)-1.56f)<.0001f,"playspace shift");
        }
        for(int style=0;style<=2;style++)
        for(int held=0;held<16;held++)
        for(int buttons=0;buttons<16;buttons++)
        {
            var gate=new StartGate();
            Check(!gate.Start(style,held,0),"initial menu click");
            int fresh=buttons&~held;
            Check(gate.Start(style,buttons,1)==(style==1 ? fresh!=0 :
                style==2 && (fresh&3)!=0 && (fresh&12)!=0),"independent controls");
            Check(!gate.Start(style,0,4.99f),"before timer");
            Check(gate.Start(style,buttons,5)==(style==0 || (style==1 ? buttons!=0 :
                (buttons&3)!=0 && (buttons&12)!=0)),"controls after release");
        }
        for(int pitch=-180;pitch<=180;pitch+=2)
        for(int roll=-180;roll<=180;roll+=15)
        for(int yaw=-180;yaw<180;yaw+=30)
        {
            var origin=Quaternion.Euler(0,yaw,0);
            var source=Quaternion.Euler(pitch,37,roll);
            Check(Quaternion.Angle(TrackingSpace.YawDifference(origin*source,source),origin)<.1f,"vertical headset alignment");
        }
        var config = new Options();
        for (int mask = 0; mask < 32768; mask++)
        {
            config.disabled = mask;
            for (int i = 0; i < 15; i++) if(i!=10) Check(config.Use(i) == ((mask & 1 << i) == 0), "mask");
        }
        var head = new Pose(new Vector3(1, 1.75f, 2), Quaternion.Euler(0, 90, 0));
        var sensor = new Pose(new Vector3(1.1f, 1, 2.1f), Quaternion.Euler(23, 11, 140));
        for (int i = 7; i <= 10; i++)
        {
            var pose = Sample.BaseOffset(i, sensor, head, 1.75f);
            var world = sensor.position + sensor.rotation * pose.position;
            Check(Mathf.Abs(world.y - (i == 10 ? 1.75f : i == 7 ? 1 : 0)) < .0001f, "height");
            Check(Mathf.Abs(world.x - 1) < .0001f, "direction");
        }
        foreach (int hz in new[] { 72, 90, 120, 144 })
        {
            var sample = new Sample();
            for (int j = 0; j < hz; j++) sample.Push(sensor, 1f / hz);
            Check(sample.Ready, "stable");
            sample.Push(head, 1f / hz);
            Check(!sample.Ready, "jump");
            Check(ExtraGoals.Gain(.1f, 1f / hz, true) > ExtraGoals.Gain(.001f, 1f / hz, true), "gain");
        }
        var root = new GameObject("reconnect").transform;
        var solver = new RootMotion.FinalIK.IKSolverVR();
        var refs = new RootMotion.FinalIK.VRIK.References { leftForearm = root, rightCalf = root };
        var driver = new ExtraGoals(solver, refs, root);
        for (int pass = 0; pass < 6; pass++)
        {
            for (int j = 0; j < 60; j++)
            {
                driver.Tick(0, pass % 2 == 1, Vector3.up, Quaternion.identity, 1f / 90);
                driver.Tick(3, pass > 0, Vector3.right, Quaternion.identity, 1f / 90);
            }
            Check((solver.leftArm.bendGoal != null) == (pass % 2 == 1), "rejoin");
            Check((solver.rightLeg.bendGoal != null) == (pass > 0), "cross talk");
        }
        UnityEngine.Object.DestroyImmediate(root.gameObject);
        Debug.Log("PASS calibration, 32768 masks including reserved head bit, adaptive gain, independent loss/rejoin");
    }
}
