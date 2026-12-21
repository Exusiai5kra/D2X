using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace D2X;

[TestClass]
public sealed class BoostConfirmationTests
{
    [TestMethod]
    [DataRow(true,2000)]
    [DataRow(true,4000)]
    [DataRow(true,8000)]
    [DataRow(false,500)]
    [DataRow(false,1000)]
    public void PollingTargetRequiresActiveFilterOnMatchingUsbInput(bool edge,int hz){
        var state=new OverclockResult(true,true,"",TargetHz:hz,IsEdge:edge);
        var frame=default(Frame);
        var input=new Status(edge?"DualSense Edge":"DualSense",Raw:frame,Rate:1000);
        Assert.AreEqual(hz,state.PollingTarget(input));
        Assert.AreEqual(0,state.PollingTarget(input with{Raw=frame with{BT=true}}));
        Assert.AreEqual(0,state.PollingTarget(input with{Raw=null}));
        Assert.AreEqual(0,state.PollingTarget(input with{Model="DualShock 4"}));
        Assert.AreEqual(0,(state with{IsEdge=!edge}).PollingTarget(input));
        Assert.AreEqual(0,(state with{Active=false,Configured=true}).PollingTarget(input));
        Assert.AreEqual(0,(state with{TargetHz=0}).PollingTarget(input));
    }

    static BoostConfirmation Arm(bool active){
        var gesture=new BoostConfirmation();
        int step=active?-120:120;
        gesture.Scroll(step,active,0);
        gesture.Scroll(step,active,1);
        Assert.AreEqual(BoostPending.None,gesture.Pending);
        gesture.Scroll(step,active,2);
        return gesture;
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ArmOnlyThenConsumeOnce(bool active){
        var gesture=Arm(active);
        Assert.AreEqual(active?BoostPending.PendingDisable:BoostPending.PendingEnable,gesture.Pending);
        gesture.LeaveFace();
        Assert.AreEqual(!active,gesture.Confirm(active,4001));
        Assert.IsNull(gesture.Confirm(active,4001));
        Assert.AreEqual(BoostPending.None,gesture.Pending);
    }

    [TestMethod]
    public void NoLateClickEvenWhenTimerWasBlocked(){
        var gesture=Arm(false);
        gesture.Scroll(120,false,3900);
        Assert.IsNull(gesture.Confirm(false,4002));
        gesture=Arm(true);
        Assert.IsFalse(gesture.Expire(4001));
        Assert.IsTrue(gesture.Expire(4002));
        Assert.IsNull(gesture.Confirm(true,4003));
    }

    [TestMethod]
    public void ReverseAndContextChangesDisarm(){
        var gesture=Arm(true);
        gesture.Scroll(120,true,100);
        Assert.AreEqual(BoostPending.None,gesture.Pending);
        Assert.IsNull(gesture.Confirm(true,101));
        gesture=Arm(false);
        gesture.Cancel();
        Assert.IsNull(gesture.Confirm(false,3));
        gesture=Arm(false);
        Assert.IsNull(gesture.Confirm(true,3));
        Assert.IsNull(gesture.Confirm(false,4));
    }

    [TestMethod]
    public void IgnoreSameStateAndResetPartialScroll(){
        var gesture=new BoostConfirmation();
        for(int i=0;i<9;i++)gesture.Scroll(-120,false,i);
        Assert.IsNull(gesture.Confirm(false,10));
        for(int i=0;i<9;i++)gesture.Scroll(120,true,i);
        Assert.IsNull(gesture.Confirm(true,10));
        gesture.Scroll(-120,true,11);
        gesture.Scroll(-120,true,12);
        gesture.LeaveFace();
        gesture.Scroll(-120,true,13);
        Assert.IsNull(gesture.Confirm(true,14));
    }

    [TestMethod]
    public void ScrollAndConfirmAllocateNothing(){
        var gesture=new BoostConfirmation();
        int changes=0;
        long start=System.GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++){
            for(int n=0;n<3;n++)gesture.Scroll(120,false,n);
            if(gesture.Confirm(false,3)==true)changes++;
        }
        long allocated=System.GC.GetAllocatedBytesForCurrentThread()-start;
        Assert.AreEqual(10000,changes);
        Assert.AreEqual(0L,allocated);
    }
}
