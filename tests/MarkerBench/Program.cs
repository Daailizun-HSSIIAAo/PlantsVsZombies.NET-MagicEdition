using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using MagicEdition.Gameplay;
using MagicEdition.Spells;
using Lawn.Modding;
class Program {
 const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
 static object Board()=>MagicSelfTest.NewBoard(100);
 static SpellDefinition Def(string id,Action<SpellContext> apply,SpellLifecycleMode mode=SpellLifecycleMode.Instant)=>new SpellDefinition{Id="audit:"+id,OwnerId="audit",StartsUnlocked=true,Targeting=SpellTargetingMode.None,Activation=SpellActivationMode.Passive,Lifecycle=new SpellLifecycle{Mode=mode},Effect=new ActionEffect(apply)};
 static void Main(string[] args){
   Console.WriteLine(Environment.Version+" "+typeof(SpellSystem).Assembly.Location);
   typeof(MagicSelfTest).GetMethod("InitTypes",flags).Invoke(null,null);
   MagicProfileStore.UsePathForTests(Path.Combine(AppContext.BaseDirectory,"testprofile.json"));
   MagicContent.Initialize(AppContext.BaseDirectory);
   bool stress=args.Contains("--stress");
   File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"markers.txt"),"");
   foreach(var count in new[]{10,50,100,250}) foreach(var spells in new[]{0,3}){
      var b=Board();
      for(int i=0;i<count;i++) MagicSelfTest.AddZombie(b,150,i%5,400+i,100+(i%5)*60,i+1);
      var zs=new SpellBoard(b).GetZombies().ToArray();
      foreach(var target in zs) for(int j=0;j<spells;j++) SpellBindings.BindOnEvent(b,target,Def("audit"+j,c=>{}),SpellBindingTriggers.CustomEvent,new SpellBindingOptions{CustomEventName="fire"});
      if(zs.Length!=count) throw new Exception("zombie count");
      var line=string.Join("|",ZombieSpellStarRenderer.BuildMarkers(b).Select(t=>$"{t.X},{t.Y},{t.SpellId},{t.Power},{t.Color.mRed},{t.Color.mGreen},{t.Color.mBlue},{t.Color.mAlpha}"));
      File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"markers.txt"),line+Environment.NewLine);
      var total=SpellBindings.GetAll(b).Length;
      int rounds=stress && count==250 && spells==3 ? 10000 : count>100?80:300;
      var previous=ZombieSpellStarRenderer.BuildMarkers(b);
      if(previous.Count>0) previous[0].SpellId="sentinel";
      int mc=0;
      for(int i=0;i<32;i++)ZombieSpellStarRenderer.BuildMarkers(b);
      var samples=new double[rounds];
      GC.Collect();
      GC.WaitForPendingFinalizers();
      long before=GC.GetAllocatedBytesForCurrentThread();
      for(int i=0;i<rounds;i++){
          long start=System.Diagnostics.Stopwatch.GetTimestamp();
          var frame=ZombieSpellStarRenderer.BuildMarkers(b);
          if(frame.Count!=total) throw new Exception("marker count mismatch");
          mc+=frame.Count;
          samples[i]=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000d/System.Diagnostics.Stopwatch.Frequency;
      }
      long bytes=(GC.GetAllocatedBytesForCurrentThread()-before)/rounds;
      if(previous.Count!=total || (total>0 && previous[0].SpellId!="sentinel")) throw new Exception("public snapshot mutated");
      Array.Sort(samples);
      Console.WriteLine($"[sample] zombies={zs.Length} bindings={total} markers={mc/rounds} rounds={rounds} bytes={bytes} median={samples[rounds/2]:F5} p95={samples[(int)(rounds*0.95)]:F5} mean={samples.Average():F5}");
   }
 }
}
