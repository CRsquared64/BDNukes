using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections;using System.Collections.Generic;using UnityEngine;using UnityEngine.UI;
[DefaultExecutionOrder(30000)] public class Probe:MonoBehaviour {
string dir;CelestialBody b;Vessel v;bool filming;Vector3d tgt;float camUp=30,look=1500;
System.Action cineFn;Vector3d? camWorld;double clat,clon,calt;bool camFree;float camE,camU,camLook,camN; // free cam: relative to lat/lon/h target
public static void Run(){foreach(var p in FindObjectsOfType<MonoBehaviour>())if(p.GetType().Name=="Probe")Destroy(p.gameObject);new GameObject("ClaudeProbe").AddComponent<Probe>();}
void Log(string s){File.AppendAllText(dir+"run.log",s+"\n");Debug.Log("[ClaudeTest] "+s);}
void Snap(string s){try{var fb=A.GetType("BDNukes.NukeFrameBudget");fb?.GetField("IgnoreUntil")?.SetValue(null,Time.realtimeSinceStartup+0.75f);}catch{}ScreenCapture.CaptureScreenshot(dir+s+".png");Log("snap "+s+" t="+Planetarium.GetUniversalTime().ToString("F1"));}
Assembly A=>AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="BDNukes");
Type T(string n)=>A.GetType("BDNukes."+n);
const BindingFlags SF=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
object Opt(){return T("NukeAftermath").GetField("Options",SF).GetValue(null);}
void SetOpt(string n,bool val){var o=Opt();o.GetType().GetField(n).SetValue(o,val);}
string Dump(object o){return string.Join(" ",o.GetType().GetFields().Select(f=>f.Name+"="+f.GetValue(o)).ToArray());}
object Call(Type t,string s,params object[] a)=>t.GetMethod(s,SF).Invoke(null,a);
IList Records=>(IList)T("NukeAftermath").GetField("Records",SF).GetValue(null);
double Winter()=>Convert.ToDouble(Call(T("NukeAftermath"),"WinterStrength",b));
void Free(double la,double lo,float east,float up,float lk,float north=0f){camN=north;clat=la;clon=lo;calt=System.Math.Max(0d,b.TerrainAltitude(la,lo,true));camE=east;camU=up;camLook=lk;camFree=true;filming=true;}
Type NF=>AppDomain.CurrentDomain.GetAssemblies().SelectMany(x=>{try{return x.GetTypes();}catch{return new Type[0];}}).First(t=>t.FullName=="BDArmory.FX.NukeFX");
void Nuke(double la,double lo,float h,float kt,float radius=3000f,bool seaRef=false){var m=NF.GetMethod("CreateExplosion",SF);var pos=(Vector3)b.GetWorldSurfacePosition(la,lo,seaRef?h:b.TerrainAltitude(la,lo,true)+h);
var args=m.GetParameters().Select(p=>{switch(p.Name){case"position":return (object)pos;case"Yield":return kt;case"blastRadius":return radius;case"thermalShock":return 1f;case"sourceVesselName":case"sourceWeaponName":return "ClaudeTest";default:return p.ParameterType.IsValueType?Activator.CreateInstance(p.ParameterType):(p.ParameterType==typeof(string)?"":null);}}).ToArray();m.Invoke(null,args);Log("nuke "+kt+"kt at "+la.ToString("F3")+","+lo.ToString("F3")+" h="+h);}
void Wipe(){Records.Clear();
 // persistent clouds: the mod restores every recorded cloud at each new blast, so clear its own record lists too
 try{var pt=T("NukePersistence");foreach(var fn in new[]{"records","recent"}){var f=pt.GetField(fn,SF);var l=f!=null?f.GetValue(null) as IList:null;if(l!=null)l.Clear();}}catch(Exception e){Log("wipe persistence: "+e.Message);}
try{Call(T("NukeCraters"),"ClearAll");}catch{}
 foreach(var go in FindObjectsOfType<GameObject>()){var n=go.name;if(n=="BDNukes_Detonation"||n=="BDNukes_WaterWaves"||n=="BDNukes_Fallout"||n=="BDNukes_GroundEffects"||n=="BDNukes_DebrisTrails"||n=="BDNukes_Firestorm"||n=="BDNukes_FalloutFootprint"||n=="BDNukes_Aftermath"||n=="BDNukes_Alarm")Destroy(go);}}
double OffLon(double la,double meters)=>meters/(b.Radius*Math.Cos(la*Math.PI/180))*180/Math.PI;
IEnumerator Warp(double seconds){double t0=Planetarium.GetUniversalTime();TimeWarp.fetch.WarpTo(t0+seconds);float w=Time.realtimeSinceStartup;while(Planetarium.GetUniversalTime()<t0+seconds-1&&Time.realtimeSinceStartup-w<60)yield return null;TimeWarp.SetRate(0,true);yield return new WaitForSecondsRealtime(1);Log("warped "+(Planetarium.GetUniversalTime()-t0).ToString("F0")+"s");}
IEnumerator Start(){
dir=KSPUtil.ApplicationRootPath+"ClaudeTest/";b=FlightGlobals.currentMainBody;v=FlightGlobals.ActiveVessel;
string stage=File.Exists(dir+"stage.txt")?File.ReadAllText(dir+"stage.txt").Trim():"1";Log("=== stage "+stage+" body="+b.name);
if(stage=="1"){yield return new WaitForSecondsRealtime(2);Snap("01-welcome");yield break;}
GameEvents.onHideUI.Fire();
if(stage=="3"){
var ve3=AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="VolumetricExplosions");var st3=ve3.GetType("VolumetricExplosions.Settings");
Log("VE.ArmoryNukes now="+st3.GetField("ArmoryNukes").GetValue(null)+" VE.CatchBDArmory="+st3.GetProperty("CatchBDArmory").GetValue(null,null));
double la=v.latitude,lo=v.longitude+OffLon(v.latitude,800);Free(la,lo,-600,3,15);
yield return new WaitForSecondsRealtime(2);Snap("04-conv-before");
var ef=AppDomain.CurrentDomain.GetAssemblies().SelectMany(x=>{try{return x.GetTypes();}catch{return new Type[0];}}).First(t=>t.FullName=="BDArmory.FX.ExplosionFx");
foreach(var mm in ef.GetMethods(BindingFlags.Static|BindingFlags.Public).Where(q=>q.Name=="CreateExplosion"))Log("EF.CreateExplosion("+string.Join(", ",mm.GetParameters().Select(p=>p.ParameterType.Name+" "+p.Name).ToArray())+")");
var m3=ef.GetMethods(BindingFlags.Static|BindingFlags.Public).First(q=>q.Name=="CreateExplosion");
var wp=(Vector3)b.GetWorldSurfacePosition(la,lo,calt+1);
var a3=m3.GetParameters().Select(p=>{var n=p.Name.ToLower();if(p.ParameterType==typeof(Vector3))return (object)((n.Contains("pos"))?wp:((Vector3)wp-(Vector3)b.position).normalized);if(p.ParameterType==typeof(float))return (object)(n.Contains("tnt")||n.Contains("mass")?400f:(n.Contains("caliber")?100f:0f));if(p.ParameterType==typeof(string))return (object)"";if(p.ParameterType==typeof(bool))return (object)false;return p.ParameterType.IsValueType?Activator.CreateInstance(p.ParameterType):null;}).ToArray();
try{m3.Invoke(null,a3);Log("conventional explosion fired");}catch(Exception e){Log("conv EXC "+e.InnerException);}
foreach(var t in new[]{0.5f,1.5f,4f}){yield return new WaitForSecondsRealtime(t);Snap("05-conv-"+t);}
Log("DONE");yield break;}
if(stage=="4"){ // winter after the stage-2 style detonation on Kerbin
Log("records="+Records.Count+" winter="+Winter());
double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6000);
Free(la,lo,-5000,40,1500);yield return new WaitForSecondsRealtime(1);Snap("10-winter-t0");
yield return Warp(120);Log("winter after 2min="+Winter());Snap("11-winter-2min");
yield return Warp(600);Log("winter after 12min="+Winter());Snap("12-winter-12min");
Free(la,lo,-5000,3000,-2500);yield return new WaitForSecondsRealtime(3);Snap("13-winter-above");
Free(la,lo,-900,25,200);yield return new WaitForSecondsRealtime(3);Snap("14-winter-ground");
Free(la,lo,-30,3,0);yield return new WaitForSecondsRealtime(3);Snap("15-snow-closeup");
GamePersistence.SaveGame("persistent",HighLogic.SaveFolder,SaveMode.OVERWRITE);Log("saved winter");Log("DONE");yield break;}
if(stage=="4b"){ // vessel-relative views of the established winter
double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6000);
camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true));
camUp=3;look=400;yield return new WaitForSecondsRealtime(3);Snap("20-ground-view");
camUp=5;look=-5;tgt=b.GetWorldSurfacePosition(v.latitude,v.longitude+OffLon(v.latitude,12),b.TerrainAltitude(v.latitude,v.longitude+OffLon(v.latitude,12),true));yield return new WaitForSecondsRealtime(3);Snap("21-snow-cover");
tgt=b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true));camUp=900;look=0;yield return new WaitForSecondsRealtime(3);Snap("22-aerial-900m");
camUp=2500;look=0;yield return new WaitForSecondsRealtime(3);Snap("23-above-deck-2500m");
camUp=6000;yield return new WaitForSecondsRealtime(3);Snap("24-high-6000m");
Log("DONE");yield break;}
if(stage=="5a"){Log("reloading saved game");var g=GamePersistence.LoadGame("persistent",HighLogic.SaveFolder,true,false);HighLogic.CurrentGame=g;g.startScene=GameScenes.FLIGHT;FlightDriver.StartAndFocusVessel(g,0);yield break;}
if(stage=="5b"){Log("after reload: records="+Records.Count+" winter="+Winter()+" opts: "+Dump(Opt()));double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6000);camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true));camUp=900;look=0;yield return new WaitForSecondsRealtime(6);Snap("30-reload-winter-aerial");camUp=3;look=400;yield return new WaitForSecondsRealtime(3);Snap("31-reload-winter-ground");Log("DONE");yield break;}
if(stage=="6"){ // yield scaling of winter
SetOpt("chosen",true);SetOpt("enabled",true);var am=T("NukeAftermath");
double la0=v.latitude,lo0=v.longitude;var rnd=new System.Random(7);
Action<float,float,int> burst=(kt,h,n)=>{for(int i=0;i<n;i++){double la=la0+(rnd.NextDouble()-.5)*0.06,lo=lo0+0.01+rnd.NextDouble()*0.06;var w=(Vector3)b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true)+h);Call(am,"Record",b,w,kt,0f);}};
camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la0,lo0+0.04,b.TerrainAltitude(la0,lo0+0.04,true));camUp=3;look=700;
var cases=new[]{new{n="1x1kt",kt=1f,h=5f,c=1},new{n="20x1kt",kt=1f,h=5f,c=20},new{n="1x10kt",kt=10f,h=10f,c=1},new{n="1x100kt",kt=100f,h=30f,c=1},new{n="1x1Mt",kt=1000f,h=30f,c=1},new{n="1x1Mt_airburst5km",kt=1000f,h=5000f,c=1},new{n="20x100kt",kt=100f,h=30f,c=20},new{n="100x10kt",kt=10f,h=10f,c=100},new{n="10x1Mt",kt=1000f,h=30f,c=10},new{n="1x5Mt",kt=5000f,h=60f,c=1},new{n="1x20Mt",kt=20000f,h=100f,c=1},new{n="1x50Mt",kt=50000f,h=200f,c=1},new{n="1x100Mt",kt=100000f,h=300f,c=1}};
foreach(var c in cases){Records.Clear();burst(c.kt,c.h,c.c);int recs=Records.Count;yield return Warp(1300);Log("CASE "+c.n+" records="+recs+" winter="+Winter().ToString("F3"));
if(c.n=="1x1Mt"||c.n=="20x100kt"||c.n=="100x10kt"||c.n=="1x50Mt"){yield return new WaitForSecondsRealtime(3);Snap("40-"+c.n);}}
Records.Clear();Log("DONE");yield break;}
if(stage=="7"){ // daylight visual comparison
SetOpt("chosen",true);SetOpt("enabled",true);var am=T("NukeAftermath");double la0=v.latitude,lo0=v.longitude;var rnd=new System.Random(11);
for(int k=0;k<40;k++){var up=((Vector3)v.GetWorldPos3D()-(Vector3)b.position).normalized;var sd=((Vector3)(Planetarium.fetch.Sun.position-b.position)).normalized;if(Vector3.Dot(up,sd)>0.55f)break;yield return Warp(900);}
Log("sun elevation dot="+Vector3.Dot(((Vector3)v.GetWorldPos3D()-(Vector3)b.position).normalized,((Vector3)(Planetarium.fetch.Sun.position-b.position)).normalized));
camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la0,lo0+0.04,b.TerrainAltitude(la0,lo0+0.04,true));camUp=3;look=350;
Records.Clear();yield return new WaitForSecondsRealtime(3);Snap("50-baseline-clear");
var cases=new[]{new{n="1x1Mt",kt=1000f,h=30f,c=1},new{n="20x100kt",kt=100f,h=30f,c=20},new{n="1x5Mt",kt=5000f,h=60f,c=1},new{n="1x50Mt",kt=50000f,h=200f,c=1}};
foreach(var c in cases){Records.Clear();for(int i=0;i<c.c;i++){double la=la0+(rnd.NextDouble()-.5)*0.06,lo=lo0+0.01+rnd.NextDouble()*0.06;Call(am,"Record",b,(Vector3)b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true)+c.h),c.kt,0f);}
foreach(var r in Records){var t=r.GetType();var f=t.GetField("ut");f.SetValue(r,(double)f.GetValue(r)-1500);var e=t.GetField("endUT");double ev=(double)e.GetValue(r);if(ev!=0)e.SetValue(r,ev-1500);}
yield return new WaitForSecondsRealtime(4);Log("CASE "+c.n+" winter="+Winter().ToString("F3"));Snap("51-"+c.n+"-ground");camUp=400;look=-100;yield return new WaitForSecondsRealtime(2);Snap("52-"+c.n+"-aerial");camUp=3;look=350;}
Records.Clear();Log("DONE");yield break;}
if(stage.StartsWith("L:")){var pr=stage.Split(':');Log("loading "+pr[1]+"/"+pr[2]);HighLogic.SaveFolder=pr[1];var g=GamePersistence.LoadGame(pr[2],pr[1],true,false);HighLogic.CurrentGame=g;g.startScene=GameScenes.FLIGHT;int idx=0;if(pr.Length>3&&pr[3]!="")idx=Math.Max(0,g.flightState.protoVessels.FindIndex(p=>p.vesselName==pr[3]));FlightDriver.StartAndFocusVessel(g,idx);yield break;}
if(stage=="8"){ // railgun aim, charge, beam
var m=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(m==null){Log("FAIL no railgun module");yield break;}
var asm=m.GetType().Assembly;var tt=asm.GetType("BDNukes.StrikeTarget");object target=Activator.CreateInstance(tt);tt.GetField("body").SetValue(target,v.mainBody);tt.GetField("lat").SetValue(target,-0.0972d);tt.GetField("lon").SetValue(target,-74.5577d);tt.GetField("name").SetValue(target,"KSC");
var aimer=asm.GetType("BDNukes.IStrikeAimer");var weapon=asm.GetType("BDNukes.IStrikeWeapon");
GameEvents.onShowUI.Fire();foreach(var c in FindObjectsOfType<Canvas>())c.enabled=true;
FlightCamera.fetch.SetTargetVessel(v);FlightCamera.fetch.SetDistance(60);TimeWarp.SetRate(0,true);
Log("railgun on "+v.mainBody.name+" alt="+v.altitude.ToString("F0")+" state SAS="+v.ActionGroups[KSPActionGroup.SAS]);Snap("60-before-alignment");
float t0=Time.realtimeSinceStartup,nl=0;var tw=(Vector3d)tt.GetProperty("World").GetValue(target);
var aimAt=aimer.GetMethod("AimAt");var tw2=(Vector3d)tt.GetProperty("World").GetValue(target);while(true){aimAt.Invoke(m,new object[]{target});var mzt=m.part.FindModelTransform("muzzle");float ang=Vector3.Angle(mzt!=null?mzt.forward:m.part.transform.forward,(Vector3)((Vector3d)tt.GetProperty("World").GetValue(target)-(Vector3d)(mzt!=null?mzt.position:m.part.transform.position)));if(Time.realtimeSinceStartup>nl){nl=Time.realtimeSinceStartup+2;Log("  t+"+(Time.realtimeSinceStartup-t0).ToString("F0")+"s angle="+ang.ToString("F1")+" aligned="+(bool)aimer.GetProperty("Aiming").GetValue(m));}if((bool)aimer.GetProperty("Aiming").GetValue(m))break;if(Time.realtimeSinceStartup-t0>150){Log("FAIL aim timeout");break;}yield return null;}
Log("Aiming property true after "+(Time.realtimeSinceStartup-t0).ToString("F1")+"s");
var mz=m.part.FindModelTransform("muzzle");Log("muzzle transform "+(mz!=null));
object[] reach={target,null,0d};bool ok=(bool)weapon.GetMethod("CanReach").Invoke(m,reach);Log("CanReach="+ok+" "+reach[1]);
Snap("61-aligned");aimAt.Invoke(m,new object[]{target});yield return new WaitForSecondsRealtime(1);
if(ok){object[] launch={target,null};weapon.GetMethod("Launch").Invoke(m,launch);Log("Launch: "+launch[1]);
foreach(var t in new[]{0.3f,0.7f,1f,1f,1f,2f,4f}){yield return new WaitForSecondsRealtime(t);Snap("62-fire-"+Time.frameCount);}}
Log("DONE");yield break;}
if(stage=="9"){ // ocean burst: waves and spray
SetOpt("chosen",true);SetOpt("enabled",true);Log("vessel "+v.situation+" alt="+v.altitude.ToString("F1"));
double la=v.latitude,lo=v.longitude+OffLon(la,3500);Log("depth at burst="+b.TerrainAltitude(la,lo,true));
camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,0);camUp=4;look=400;yield return new WaitForSecondsRealtime(2);Snap("70-sea-before");
Nuke(la,lo,60,1000f,3000f);Log("records="+Records.Count+" kinds="+string.Join(",",Records.Cast<object>().Select(r=>(string)r.GetType().GetField("kind").GetValue(r)).ToArray()));
foreach(var t in new[]{1f,3f,5f,8f,15f,25f}){yield return new WaitForSecondsRealtime(t==1f?1f:t-new[]{1f,3f,5f,8f,15f}[Array.IndexOf(new[]{1f,3f,5f,8f,15f,25f},t)-1]);Snap("71-sea-t"+t);}
Log("sea level after (vessel alt)="+v.altitude.ToString("F2"));Log("DONE");yield break;}
if(stage=="10"){ // airless world: debris ring
SetOpt("chosen",true);SetOpt("enabled",true);Log("on "+b.name+" atmosphere="+b.atmosphere);
double la=v.latitude,lo=v.longitude+OffLon(la,5000);camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true));camUp=3;look=300;yield return new WaitForSecondsRealtime(2);Snap("80-mun-before");
Nuke(la,lo,40,5000f,3000f);Log("records="+Records.Count+" kinds="+string.Join(",",Records.Cast<object>().Select(r=>(string)r.GetType().GetField("kind").GetValue(r)).ToArray()));
foreach(var t in new[]{2f,6f}){yield return new WaitForSecondsRealtime(t);Snap("81-mun-t"+t);}
int before=FlightGlobals.Vessels.Count;yield return Warp(1200);Log("vessels "+before+" -> "+FlightGlobals.Vessels.Count+" debris="+FlightGlobals.Vessels.Count(x=>x.vesselName!=null&&x.vesselName.ToLower().Contains("debris")));
camUp=3;look=1500;yield return new WaitForSecondsRealtime(2);Snap("82-mun-ring-sky");camUp=2000;look=-300;yield return new WaitForSecondsRealtime(2);Snap("83-mun-aerial");Log("DONE");yield break;}
if(stage=="16"){ // Mun ring from orbital altitude
SetOpt("chosen",true);SetOpt("enabled",true);Log("on "+b.name);
double la=v.latitude,lo=v.longitude;double lo2=lo+OffLon(la,3000);camFree=true;filming=true;clat=la;clon=lo;calt=18500;camE=-9000;camU=0;camLook=0;yield return new WaitForSecondsRealtime(2);Snap("160-ring-before");
Nuke(la,lo2,40,5000f,3000f);
foreach(var t in new[]{3f,8f,20f,40f}){yield return new WaitForSecondsRealtime(t);Snap("161-ring-t"+t);}
yield return Warp(1800);yield return new WaitForSecondsRealtime(2);Snap("162-ring-warp300");
yield return Warp(1200);yield return new WaitForSecondsRealtime(2);Snap("163-ring-warp1200");yield return Warp(600);yield return new WaitForSecondsRealtime(2);Snap("164-ring-warp3600");foreach(var r in Records){var T=r.GetType();Log("  rec "+string.Join(" ",new[]{"kind","ut","endUT","W"}.Select(n=>n+"="+(T.GetField(n)!=null?T.GetField(n).GetValue(r):"?")).ToArray())+" now="+Planetarium.GetUniversalTime().ToString("F0"));}Log("DONE");yield break;}
if(stage=="CV"){ // cloud style comparison. cv.txt: "mode;styles;kt kt;env[;adapt]"  mode perf|snap, styles "0 1", env land|air|sea
SetOpt("chosen",true);SetOpt("enabled",true);
var NSc=T("NukeSettings");var cc=NSc.GetProperty("Current",SF)!=null?NSc.GetProperty("Current",SF).GetValue(null,null):NSc.GetField("Current",SF).GetValue(null);var ctt=cc.GetType();
ctt.GetField("blastAlert").SetValue(cc,false);ctt.GetField("cinematicSlowMo").SetValue(cc,false);
string[] cvp=File.ReadAllText(dir+"wd.txt").Trim().Split(';');string cvMode=cvp[0];int[] cvStyles=Array.ConvertAll(cvp[1].Split(' '),int.Parse);float[] cvKts=Array.ConvertAll(cvp[2].Split(' '),float.Parse);string cvEnv=cvp.Length>3?cvp[3]:"land";bool cvAdapt=cvp.Length>4&&cvp[4]=="1";
ctt.GetField("adaptivePerformance").SetValue(cc,cvAdapt);
if(cvMode=="perf"){QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;}
var perfT=T("NukePerf");var perfOn=perfT.GetField("On",SF);var perfSkip=perfT.GetField("SkipCompositor",SF);
Log("CV mode="+cvMode+" env="+cvEnv+" adapt="+cvAdapt+" res="+ctt.GetField("volumetricResolution").GetValue(cc)+" steps="+ctt.GetField("volumetricSteps").GetValue(cc)+" screen="+Screen.width+"x"+Screen.height);
b=v.mainBody;double bla=cvEnv=="sea"?-6.5:v.latitude,blo=cvEnv=="sea"?-129.7:v.longitude;
for(int k=0;k<40;k++){var up0=((Vector3)b.GetWorldSurfacePosition(bla,blo,0)-(Vector3)b.position).normalized;var sd0=((Vector3)(Planetarium.fetch.Sun.position-b.position)).normalized;if(Vector3.Dot(up0,sd0)>0.5f)break;yield return Warp(900);}
foreach(float kt in cvKts)foreach(int style in cvStyles){
 Wipe();ctt.GetField("cloudStyle").SetValue(cc,style);yield return new WaitForSecondsRealtime(2f);
 float R=70f*Mathf.Pow(kt,0.4f);float H=Mathf.Min(4500f*Mathf.Pow(kt,0.25f)+1500f,90000f);float dist=Mathf.Max(1500f,H*Mathf.Lerp(1f,2.4f,Mathf.Clamp01((Mathf.Log10(kt)-2f)/2.7f)));
 double la=bla,lo=blo+OffLon(bla,dist);
 camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,cvEnv=="sea"?0:b.TerrainAltitude(la,lo,true));float cu=4f+0.9f*dist*dist/(2f*(float)b.Radius);float lk=0.5f*H-cu*0.5f;camUp=cu;look=lk;
 float hh=cvEnv=="land"?3f:cvEnv=="air"?Mathf.Max(800f,2.2f*R):-Mathf.Min(0.5f*R,300f);
 if(cvMode=="perf"){
  // baseline: nothing going off
  yield return null;float bs=0;int bn=0;float bt=Time.realtimeSinceStartup;while(Time.realtimeSinceStartup-bt<4f){bs+=Time.unscaledDeltaTime;bn++;yield return null;}
  Log("PERF style="+style+" kt="+kt+" baseline avg="+(1000f*bs/Mathf.Max(1,bn)).ToString("F2")+"ms");
  perfT.GetMethod("Reset",SF).Invoke(null,null);perfOn.SetValue(null,true);perfSkip.SetValue(null,false);
  int gc0=GC.CollectionCount(0);long mem0=UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
  Nuke(la,lo,hh,kt,3000f,cvEnv=="sea");float t0=Time.realtimeSinceStartup;
  float[] edges={5f,15f,28f,33f,38f,43f,48f,53f,60f};string[] names={"0-5s","5-15s","15-28s","28-33s(SKIP-ALL-CLOUD-PASSES)","33-38s(no shadow)","38-43s(no fireLight)","43-48s(no shockShell)","48-53s(cloud march only)","53-60s"};
  var fN=perfT.GetField("NoShadow",SF);var fF=perfT.GetField("NoFireLight",SF);var fK=perfT.GetField("NoShock",SF);
  int seg=0;double sum=0,sumsq=0;int cnt=0;float worst=0;var all=new List<float>();int hitch=0;
  while(seg<edges.Length){float el=Time.realtimeSinceStartup-t0;
   perfSkip.SetValue(null,seg==3);fN.SetValue(null,seg==4||seg==7);fF.SetValue(null,seg==5||seg==7);fK.SetValue(null,seg==6||seg==7);
   float dt=Time.unscaledDeltaTime;sum+=dt;cnt++;if(dt>worst)worst=dt;all.Add(dt);if(dt>0.05f)hitch++;
   if(el>=edges[seg]){all.Sort();float p95=all[Mathf.Min(all.Count-1,(int)(all.Count*0.95f))];
    int ps=0;long parts=0;foreach(var p in FindObjectsOfType<ParticleSystem>()){if(!p.isPlaying)continue;ps++;parts+=p.particleCount;}
    string ad="";try{ad=(string)T("NukeFXManager").GetMethod("AdaptiveStatus",SF).Invoke(null,null);}catch{}
    Log("PERF style="+style+" kt="+kt+" "+names[seg]+" avg="+(1000.0*sum/cnt).ToString("F2")+"ms fps="+(cnt/sum).ToString("F1")+" p95="+(1000f*p95).ToString("F1")+" worst="+(1000f*worst).ToString("F1")+"ms hitches(>50ms)="+hitch+" frames="+cnt+" playingPS="+ps+" particles="+parts+" coverDiv="+(T("NukeVolumetric").GetField("coverDivisor",BindingFlags.Static|BindingFlags.NonPublic)?.GetValue(null))+" | "+ad);
    sum=0;cnt=0;worst=0;all.Clear();hitch=0;seg++;}
   yield return null;}
  fN.SetValue(null,false);fF.SetValue(null,false);fK.SetValue(null,false);
  perfSkip.SetValue(null,false);
  Log("PERF style="+style+" kt="+kt+" GC0 collections="+(GC.CollectionCount(0)-gc0)+" mono growth="+((UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()-mem0)/1024)+"KB");
  Log("PERF style="+style+" kt="+kt+" CPU sections (60s):\n"+(string)perfT.GetMethod("Report",SF).Invoke(null,null));
  perfOn.SetValue(null,false);
 } else {
  var angles=new List<(string n,float e,float nn,float u,float lk)>{("",-dist,0f,cu,lk),("close",-0.45f*dist,0f,cu*0.5f+25f,0.4f*H)};
  Nuke(la,lo,hh,kt,3000f,cvEnv=="sea");float t0=Time.realtimeSinceStartup;var fxP=T("NukeFXManager").GetProperty("FxTime",SF);double fx0=(double)fxP.GetValue(null,null);
  foreach(float ts in new[]{3f,10f,30f,90f}){while((double)fxP.GetValue(null,null)-fx0<ts)yield return null; // the effects clock (slow frames slow it), so both styles are shot at the same cloud age
   Log("snap clock style="+style+" kt="+kt+" fx="+ts+" real="+(Time.realtimeSinceStartup-t0).ToString("F1"));
   foreach(var an in angles){Free(la,lo,an.e,an.u,an.lk,an.nn);yield return null;yield return null;yield return new WaitForEndOfFrame();Snap("cv-"+cvEnv+"-"+kt.ToString("0.##")+"kt-s"+style+"-t"+ts.ToString("0")+(an.n==""?"":"-"+an.n));yield return null;}}
  yield return new WaitForSecondsRealtime(1.5f);
 }
 Wipe();}
Log("CVDONE");Log("DONE");yield break;}
if(stage=="M"){ // every yield in every environment, one session. matrix.txt: "land air water;kt kt kt". A shot at the blast, +5, +30, +60, +90 s.
SetOpt("chosen",true);SetOpt("enabled",true);
{var NS=T("NukeSettings");var cur=NS.GetProperty("Current",SF)?.GetValue(null)??NS.GetField("Current",SF).GetValue(null);cur.GetType().GetField("blastAlert").SetValue(cur,false);cur.GetType().GetField("cinematicSlowMo").SetValue(cur,false);
 // quality: "game" (default) keeps the player's own settings and adaptive quality; "full" forces full resolution, 128 steps, no adaptive drop
 var ct=cur.GetType();if(File.Exists(dir+"quality.txt")&&File.ReadAllText(dir+"quality.txt").Trim()=="full"){ct.GetField("volumetricQuality").SetValue(cur,Enum.Parse(ct.GetField("volumetricQuality").FieldType,"Custom"));
 ct.GetField("volumetricResolution").SetValue(cur,1);ct.GetField("volumetricSteps").SetValue(cur,128);ct.GetField("adaptivePerformance").SetValue(cur,false);}
 Log("quality: "+ct.GetField("volumetricQuality").GetValue(cur)+" res="+ct.GetField("volumetricResolution").GetValue(cur)+" steps="+ct.GetField("volumetricSteps").GetValue(cur)+" adaptive="+ct.GetField("adaptivePerformance").GetValue(cur));}string[] mp=File.ReadAllText(dir+"matrix.txt").Trim().Split(';');string[] envs=mp[0].Split(' ');float[] kts=Array.ConvertAll(mp[1].Split(' '),float.Parse);
foreach(string env in envs){
 // no reload and no vessel switch: the camera is free, so each environment is just a different site (water: open ocean west of the land probe)
 v=FlightGlobals.ActiveVessel;b=v.mainBody;double bla=env=="water"?-6.5:v.latitude,blo=env=="water"?-129.7:v.longitude;
 for(int k=0;k<40;k++){var up=((Vector3)b.GetWorldSurfacePosition(bla,blo,0)-(Vector3)b.position).normalized;var sd=((Vector3)(Planetarium.fetch.Sun.position-b.position)).normalized;if(Vector3.Dot(up,sd)>0.5f)break;yield return Warp(900);}
 Log("MATRIX "+env+" at lat="+bla.ToString("F2")+" lon="+blo.ToString("F2"));
 foreach(float kt in kts){
  Wipe();
  float R=70f*Mathf.Pow(kt,0.4f);float H=Mathf.Min(4500f*Mathf.Pow(kt,0.25f)+1500f,90000f);float dist=Mathf.Max(1500f,H*Mathf.Lerp(1f,2.4f,Mathf.Clamp01((Mathf.Log10(kt)-2f)/2.7f))); // the dust wall of a big yield swamps the frame, so stand further back
  double sg=1d;if(env=="land"){foreach(double cand in new[]{1d,-1d}){double lt=blo+cand*OffLon(bla,dist);if(b.TerrainAltitude(bla,lt,true)>30d&&b.TerrainAltitude(bla,blo+cand*OffLon(bla,dist*0.5f),true)>0d){sg=cand;break;}}Log("MATRIX land target side="+(sg>0?"east":"west")+" terrain there="+b.TerrainAltitude(bla,blo+sg*OffLon(bla,dist),true).ToString("F0")+" m");}
  double la=bla,lo=blo+sg*OffLon(bla,dist);
  camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,env=="water"?0:b.TerrainAltitude(la,lo,true));camUp=4f+0.9f*dist*dist/(2f*(float)b.Radius);look=0.5f*H-camUp*0.5f;
  // several angles per blast, all on the free camera (it works anywhere): wide side-on, a close low one, a high aerial one
  // looking down, and one from the north. name suffix: wide has none
  var angles=new List<(string n,float e,float nn,float u,float lk)>{
   ("",-(float)sg*dist,0f,camUp,look),
   ("close",-(float)sg*0.45f*dist,0f,camUp*0.5f+25f,0.4f*H),
   ("high",-(float)sg*0.7f*dist,0f,camUp+0.55f*H,0.25f*H),
   ("north",0f,-0.9f*dist,camUp,look)};
  // water only: a low camera a few km from the blast, sea level, looking along the surface: the wave train itself
  if(env=="water")angles.Add(("wave",-Mathf.Clamp(6f*R,3000f,10000f),0f,60f,0.05f*H));
  float h=env=="land"?3f:env=="air"?Mathf.Max(800f,2.2f*R):-Mathf.Min(0.5f*R,300f);
  Nuke(la,lo,h,kt,3000f,env=="water");float t0=Time.realtimeSinceStartup;
  foreach(float ts in new[]{1.5f,5f,30f,60f,90f}){while(Time.realtimeSinceStartup-t0<ts)yield return null;
   if(env=="water"){try{var ww=GameObject.Find("BDNukes_WaterWaves");if(ww==null)Log("  waves: no object");else{foreach(var mr in ww.GetComponentsInChildren<MeshRenderer>(true)){var mf=mr.GetComponent<MeshFilter>();var vs2=mf.sharedMesh.vertices;float mx=-1e9f,mn=1e9f;foreach(var q in vs2){if(q.y>mx)mx=q.y;if(q.y<mn)mn=q.y;}Log("  waves: "+mr.gameObject.name+" active="+mr.gameObject.activeInHierarchy+" enabled="+mr.enabled+" shader="+(mr.sharedMaterial!=null?mr.sharedMaterial.shader.name:"null")+" verts="+vs2.Length+" y["+mn.ToString("F1")+","+mx.ToString("F1")+"] queue="+(mr.sharedMaterial!=null?mr.sharedMaterial.renderQueue:0)+" layer="+mr.gameObject.layer);}}}catch(Exception e){Log("  waves diag: "+e.Message);}}
   foreach(var an in angles){Free(la,lo,an.e,an.u,an.lk,an.nn);yield return null;yield return null;yield return new WaitForEndOfFrame();Snap("m-"+env+"-"+kt.ToString("0.##")+"kt-t"+(ts<2?"0":ts.ToString("0"))+(an.n==""?"":"-"+an.n));yield return null;}}
  yield return new WaitForSecondsRealtime(1.5f); // let the last screenshot finish before the scene is wiped
  Log("  "+env+" "+kt+"kt done dist="+dist.ToString("F0")+" h="+h.ToString("F0"));}
 Wipe();}
Log("MDONE "+string.Join(" ",envs));yield break;}
if(stage=="DIRECTOR"){ // director mode: fire the O.D.I.N railgun with directorMode on and let the mod film it; screenshots every 0.7 s. directorFull and the target come from odin.txt ("Body lat lon kt", first line).
 SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
 var curD=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);var ctD=curD.GetType();
 ctD.GetField("directorMode").SetValue(curD,true);ctD.GetField("directorFull").SetValue(curD,true);ctD.GetField("worldDamage").SetValue(curD,true);ctD.GetField("blastAlert").SetValue(curD,false);
 var gunD=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gunD==null){Log("FAIL no railgun");Log("DONE");yield break;}
 var asmD=gunD.GetType().Assembly;var ttD=asmD.GetType("BDNukes.StrikeTarget");var aimerD=asmD.GetType("BDNukes.IStrikeAimer");var weaponD=asmD.GetType("BDNukes.IStrikeWeapon");var yfD=gunD.GetType().GetField("yieldOverrideKt",BindingFlags.NonPublic|BindingFlags.Instance);
 string[] ol=File.ReadAllText(dir+"odin.txt").Split('\n')[0].Trim().Split(' ');var tb=FlightGlobals.Bodies.Find(x=>x.bodyName==ol[0]);
 object tgD=Activator.CreateInstance(ttD);ttD.GetField("body").SetValue(tgD,tb);ttD.GetField("lat").SetValue(tgD,double.Parse(ol[1]));ttD.GetField("lon").SetValue(tgD,double.Parse(ol[2]));ttD.GetField("name").SetValue(tgD,tb.bodyName);
 TimeWarp.SetRate(0,true);var aimD=aimerD.GetMethod("AimAt");float aw2=Time.realtimeSinceStartup;
 while(true){aimD.Invoke(gunD,new object[]{tgD});if((bool)aimerD.GetProperty("Aiming").GetValue(gunD,null))break;if(Time.realtimeSinceStartup-aw2>150){Log("aim timeout");break;}yield return null;}
 object[] lauD={tgD,null};yfD.SetValue(gunD,float.Parse(ol[3]));weaponD.GetMethod("Launch").Invoke(gunD,lauD);Log("Launch: "+lauD[1]);
 float t0D=Time.realtimeSinceStartup;int nD=0;while(Time.realtimeSinceStartup-t0D<34f){yield return new WaitForSecondsRealtime(0.7f);yield return new WaitForEndOfFrame();Snap("d-"+nD.ToString("D2")+(MapView.MapIsEnabled?"-map":""));nD++;}
 Log("DIRECTOR shots="+nD+" directorActive="+(T("NukeDirector").GetProperty("Active",SF)!=null?T("NukeDirector").GetProperty("Active",SF).GetValue(null,null):"?"));Log("DONE");yield break;}
if(stage=="DEF"){ // O.D.I.N defence game: drill, authorisation prompt, magazine, a missed rock hitting the world, an empty magazine
 SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
 var cur=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);var ct=cur.GetType();
 ct.GetField("worldDamage").SetValue(cur,true);ct.GetField("blastAlert").SetValue(cur,false);ct.GetField("worldKillScale").SetValue(cur,1f);
 TimeWarp.SetRate(0,true);var kerb=v.mainBody;
 var gun=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gun==null){Log("DEF FAIL no railgun");Log("DONE");yield break;}
 var ctl=gun.part.AddModule("ModuleNukeDefenceController",true);ctl.OnStart(PartModule.StartState.Flying);var cty=ctl.GetType();
 Action<string,object> SetC=(n,val)=>cty.GetField(n).SetValue(ctl,val);Func<string,object> GetC=n=>cty.GetField(n).GetValue(ctl);
 SetC("armed",true);SetC("authorise",true);SetC("authoriseAuto",0f);SetC("threatsOnly",true);SetC("shotsLeft",-1d);
 var drillT=T("NukeDefenceDrill");var authT=T("NukeDefenceAuth");var openD=authT.GetField("Open",SF).GetValue(null) as IDictionary;
 var wd=T("NukeWorldDamage");Func<double>Frac=()=>(double)wd.GetMethod("Fraction",SF).Invoke(null,new object[]{kerb});
 Log("DEF magazine capacity="+GetC("magazine")+" shotsLeft(start)="+GetC("shotsLeft"));
 // 1. a drill rock, ask first
 var rock=drillT.GetMethod("Spawn",SF).Invoke(null,new object[]{kerb,1200.0,1}) as Vessel;Log("DEF drill spawned="+(rock!=null)+(rock!=null?" "+rock.vesselName:""));
 if(rock==null){Log("DEF FAIL spawn");Log("DONE");yield break;}
 Log("DEF ledger at start="+Frac().ToString("P2"));
 float t0=Time.realtimeSinceStartup;while(Time.realtimeSinceStartup-t0<150&&openD.Count==0)yield return null;
 Log("DEF prompt open="+openD.Count+" status="+GetC("status")+" waited="+(Time.realtimeSinceStartup-t0).ToString("F1"));
 yield return new WaitForSecondsRealtime(1.5f);Snap("def-1-prompt");
 var goV=Enum.Parse(authT.GetNestedType("Verdict",BindingFlags.NonPublic|BindingFlags.Public),"Go");
 foreach(var rq in new ArrayList(openD.Values)){rq.GetType().GetField("verdict").SetValue(rq,goV);}
 Log("DEF approved (UT "+Planetarium.GetUniversalTime().ToString("F0")+")");
 t0=Time.realtimeSinceStartup;bool gone=false;while(Time.realtimeSinceStartup-t0<240){if(openD.Count>0)foreach(var rq in new ArrayList(openD.Values)){rq.GetType().GetField("verdict").SetValue(rq,goV);}if(rock.state==Vessel.State.DEAD||!FlightGlobals.Vessels.Contains(rock)){gone=true;break;}if(((int)(Time.realtimeSinceStartup-t0))%10==0)Log("  status="+GetC("status")+" shotsLeft="+GetC("shotsLeft"));yield return new WaitForSecondsRealtime(1f);}
 Log("DEF rock destroyed="+gone+" after "+(Time.realtimeSinceStartup-t0).ToString("F0")+"s status="+GetC("status")+" shotsLeft="+GetC("shotsLeft")+" promptsOpen="+openD.Count+" ledger="+Frac().ToString("P2"));
 yield return new WaitForSecondsRealtime(3f);Snap("def-2-after-shot");
 // 2. a rock we let through: it hits Kerbin and counts in the ledger
 SetC("armed",false);double f0=Frac();var rock2=drillT.GetMethod("Spawn",SF).Invoke(null,new object[]{kerb,1200.0,2}) as Vessel;Log("DEF miss-drill spawned="+(rock2!=null)+" ledger before="+f0.ToString("P2"));
 yield return Warp(1300);yield return new WaitForSecondsRealtime(4f);
 Log("DEF after impact: ledger="+Frac().ToString("P2")+" stage="+wd.GetMethod("Stage",SF).Invoke(null,new object[]{kerb})+" rock alive="+(rock2!=null&&rock2.state!=Vessel.State.DEAD&&FlightGlobals.Vessels.Contains(rock2)));
 Snap("def-3-impact");
 // 3. an empty magazine does not fire
 SetC("armed",true);SetC("authorise",false);SetC("shotsLeft",0d);SetC("budgetUT",Planetarium.GetUniversalTime());SetC("nextShotUT",0d);
 var rock3=drillT.GetMethod("Spawn",SF).Invoke(null,new object[]{kerb,1200.0,0}) as Vessel;yield return new WaitForSecondsRealtime(8f);
 Log("DEF empty magazine: status="+GetC("status")+" rock alive="+(rock3!=null&&FlightGlobals.Vessels.Contains(rock3)&&rock3.state!=Vessel.State.DEAD));
 Log("DEFDONE");yield break;}
if(stage=="UI"){ // settings window sections and the four alert themes
 SetOpt("chosen",true);SetOpt("enabled",true);Wipe();TimeWarp.SetRate(0,true);
 var cur=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);var ct=cur.GetType();
 var win=FindObjectOfType(T("NukeSettingsWindow"));var wt=win.GetType();var exp=wt.GetField("expanded",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(win) as System.Collections.Generic.HashSet<string>;var showF=wt.GetField("show",BindingFlags.NonPublic|BindingFlags.Instance);var uiHF=wt.GetField("uiHidden",BindingFlags.NonPublic|BindingFlags.Instance);Log("UI window uiHidden="+uiHF.GetValue(win)+" gameUIEnabled="+(GameSettings.ADVANCED_TWEAKABLES?"":"")+"");try{GameEvents.onShowUI.Fire();}catch{}uiHF.SetValue(win,false);
 foreach(var sec in new[]{"Test scenarios","Graphics quality","World damage","Detonation alert","Player tools","Burst effects"}){exp.Clear();exp.Add(sec);showF.SetValue(win,true);uiHF.SetValue(win,false);yield return new WaitForSecondsRealtime(0.8f);yield return new WaitForEndOfFrame();Snap("ui-"+sec.Replace(' ','_'));}
 showF.SetValue(win,false);
 ct.GetField("blastAlert").SetValue(cur,true);ct.GetField("blastAlertSound").SetValue(cur,false);
 var alertT=T("NukeAlert");var fx=FlightGlobals.currentMainBody;
 for(int th=0;th<4;th++){ct.GetField("alertTheme").SetValue(cur,th);Records.Clear();var pos=(Vector3)fx.GetWorldSurfacePosition(v.latitude+8,v.longitude,0);alertT.GetMethod("OnDetonation",SF).Invoke(null,new object[]{fx,pos,th==1?3e5f:20000f,0f});yield return new WaitForSecondsRealtime(2.5f);yield return new WaitForEndOfFrame();Snap("ui-alert-theme"+th);}
 // settings round trip through the real ConfigNode
 Log("UI done");Log("DONE");yield break;}
if(stage=="CREW"){ // #7: a crewed vessel is left alone by the cinematic camera unless "include crewed vessels" is on
 SetOpt("chosen",true);SetOpt("enabled",true);GameEvents.onShowUI.Fire();filming=false;Wipe();
 var cur=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);var ct=cur.GetType();
 ct.GetField("cinematicCamera").SetValue(cur,true);ct.GetField("blastAlert").SetValue(cur,false);ct.GetField("cinematicSlowMo").SetValue(cur,false);
 var k=HighLogic.CurrentGame.CrewRoster.GetNewKerbal();v.parts[0].CrewCapacity=Math.Max(1,v.parts[0].CrewCapacity);v.parts[0].AddCrewmember(k);v.CrewListSetDirty();Log("CREW crew count="+v.GetCrewCount()+" partCrew="+v.parts[0].protoModuleCrew.Count);
 var camT=T("NukeCinematicCamera");var actP=camT.GetProperty("Active",SF);
 foreach(bool crewed in new[]{false,true}){
  ct.GetField("cinematicCameraCrewed").SetValue(cur,crewed);Wipe();FlightCamera.fetch.SetTargetVessel(v);FlightCamera.fetch.SetDistance(80);yield return new WaitForSecondsRealtime(3);
  double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6500);float d0=FlightCamera.fetch.Distance;float t0=Time.realtimeSinceStartup;Nuke(la,lo,30,20000f,3000f);float prev=d0,maxj=0,maxd=d0;bool everActive=false;
  while(Time.realtimeSinceStartup-t0<14){float d=FlightCamera.fetch.Distance;maxj=Mathf.Max(maxj,Mathf.Abs(d-prev));prev=d;maxd=Mathf.Max(maxd,d);everActive|=(bool)actP.GetValue(null,null);yield return null;}
  Log("CREW crewedSetting="+crewed+" cinematic camera engaged="+everActive+" start dist="+d0.ToString("F0")+" max dist="+maxd.ToString("F0")+" max single-frame jump="+maxj.ToString("F1")+" vesselAlive="+(v!=null&&!v.packed));
  Snap("crew-"+(crewed?"included":"left-alone"));yield return new WaitForSecondsRealtime(1.5f);}
 Log("CREWDONE");yield break;}
if(stage=="CRAFT"){ // the O.D.I.N. Trainer craft: loads with only stock + BDArmory + BDNukes parts, one connected tree, the right modules
 var cn=ConfigNode.Load(dir+"odin-trainer.craft");Log("CRAFT node="+(cn!=null)+" parts="+(cn!=null?cn.GetNodes("PART").Length:-1)+" version="+(cn!=null?cn.GetValue("version"):"-")+" path="+dir+"odin-trainer.craft exists="+File.Exists(dir+"odin-trainer.craft"));
 ShipConstruct ship=null;try{if(cn!=null){ship=new ShipConstruct();if(!ship.LoadShip(cn))ship=null;}}catch(Exception ce){Log("CRAFT exception: "+ce);}
 if(ship==null){Func<ConfigNode,string> tl=c=>{try{var sc=new ShipConstruct();bool ok=sc.LoadShip(c);return ok?"ok("+sc.parts.Count+")":"false";}catch(Exception e){return "exc "+e.GetType().Name+": "+e.Message;}};
  try{var ctlc=ConfigNode.Load(Path.GetFullPath(Path.Combine(Application.dataPath,"../GameData/BDArmory/craft/BDA - Test Platform.craft")));Log("CRAFT control (BDArmory test platform): "+(ctlc==null?"unreadable":tl(ctlc)));}catch(Exception e){Log("CRAFT control error "+e.Message);}
  try{var pn=cn.GetNodes("PART");for(int k=1;k<=pn.Length;k++){var c2=new ConfigNode();foreach(ConfigNode.Value vv in cn.values)c2.AddValue(vv.name,vv.value);for(int j=0;j<k;j++)c2.AddNode(pn[j]);Log("CRAFT first "+k+" parts ("+pn[k-1].GetValue("part")+"): "+tl(c2));}}catch(Exception e){Log("CRAFT bisect error "+e.Message);}
  try{
   Func<string,Action<ConfigNode>,ConfigNode> mk=(nm,edit)=>{var c0=ConfigNode.Load(dir+"odin-trainer.craft");edit(c0);return c0;};
   Action<string,Action<ConfigNode>> variant=(nm,edit)=>{var c0=mk(nm,edit);Log("CRAFT variant "+nm+": "+tl(c0));};
   Action<ConfigNode> one=c0=>{var pn=c0.GetNodes("PART");c0.RemoveNodes("PART");var p0=pn[0];p0.RemoveValues("link");p0.RemoveValues("attN");c0.AddNode(p0);};
   variant("v1.3.0 header",c0=>c0.SetValue("version","1.3.0"));
   variant("1 part, links removed",one);
   variant("1 part, links+nodes removed",c0=>{one(c0);var p0=c0.GetNode("PART");p0.RemoveNodes("EVENTS");p0.RemoveNodes("ACTIONS");p0.RemoveNodes("MODULE");p0.RemoveNodes("RESOURCE");});
   variant("1 part, minimal header",c0=>{one(c0);foreach(var k in new[]{"steamPublishedFileId","persistentId","rot","missionFlag","vesselType","OverrideDefault","OverrideActionControl","OverrideAxisControl","OverrideGroupNames"})c0.RemoveValues(k);});
   variant("1 part, no part persistentId",c0=>{one(c0);c0.GetNode("PART").RemoveValues("persistentId");});
   variant("1 part, type SPH",c0=>{one(c0);c0.SetValue("type","SPH");});
   var modern=ConfigNode.Load(Path.GetFullPath(Path.Combine(Application.dataPath,"../Ships/VAB/Ariane 5.craft")));Log("CRAFT control (stock-era Ariane 5, version "+(modern!=null?modern.GetValue("version"):"-")+"): "+(modern==null?"unreadable":tl(modern)));
  }catch(Exception e){Log("CRAFT variants error "+e);}
  Log("CRAFT load failed");Log("CRAFTDONE");yield break;}
 int orphan=0;foreach(var p in ship.parts){if(p!=ship.parts[0]&&p.parent==null)orphan++;Log("  "+p.partInfo.name+" ("+p.partInfo.partUrl+") parent="+(p.parent!=null?p.parent.partInfo.name:"-")+" modules="+p.Modules.Count+" y="+p.transform.position.y.ToString("F2"));}
 bool rail=false,ctl=false;foreach(var p in ship.parts)foreach(PartModule m in p.Modules){if(m.moduleName=="ModuleNukeRailgun")rail=true;if(m.moduleName=="ModuleNukeDefenceController")ctl=true;}
 Log("CRAFT parts="+ship.parts.Count+" root="+ship.parts[0].partInfo.name+" orphans="+orphan+" railgun="+rail+" controller="+ctl+" mass="+ship.parts.Sum(pp=>pp.mass).ToString("F2")+" size="+ship.shipSize);
 Log("CRAFTDONE");yield break;}
if(stage=="11"){ // crater scar + Fill in all craters
SetOpt("chosen",true);SetOpt("enabled",true);double la=v.latitude,lo=v.longitude+OffLon(la,4000);double h0=b.TerrainAltitude(la,lo,true);
camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,h0);camUp=250;look=0;yield return new WaitForSecondsRealtime(3);Snap("90-crater-before");
Nuke(la,lo,3,2000f,3000f);yield return new WaitForSecondsRealtime(6);Log("terrain h before="+h0.ToString("F1")+" after="+b.TerrainAltitude(la,lo,true).ToString("F1"));Snap("91-crater-after");
Log("craters status: "+Call(T("NukeCraters"),"Status"));
int n=Convert.ToInt32(T("NukeCraters").GetField("Craters",SF)?.GetValue(null) is IList L?L.Count:-1);Log("crater list count="+n);
Call(T("NukeCraters"),"ClearAll");yield return new WaitForSecondsRealtime(6);Log("after ClearAll terrain h="+b.TerrainAltitude(la,lo,true).ToString("F1")+" status: "+Call(T("NukeCraters"),"Status"));Snap("92-crater-filled");Log("DONE");yield break;}
if(stage=="12"){ // camera easing on a 20 Mt blast
SetOpt("chosen",true);SetOpt("enabled",true);GameEvents.onShowUI.Fire();filming=false;
FlightCamera.fetch.SetTargetVessel(v);FlightCamera.fetch.SetDistance(80);yield return new WaitForSecondsRealtime(3);
double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6500);Log("camera distance before="+FlightCamera.fetch.Distance.ToString("F1")+" mode="+FlightCamera.fetch.mode);
float t0=Time.realtimeSinceStartup;Nuke(la,lo,30,20000f,3000f);float nl=0;float prev=FlightCamera.fetch.Distance;float maxjump=0;
while(Time.realtimeSinceStartup-t0<8){float d=FlightCamera.fetch.Distance;maxjump=Mathf.Max(maxjump,Mathf.Abs(d-prev));prev=d;if(Time.realtimeSinceStartup>nl){nl=Time.realtimeSinceStartup+0.25f;Log("  t="+(Time.realtimeSinceStartup-t0).ToString("F2")+" dist="+d.ToString("F0")+" pitch="+FlightCamera.fetch.camPitch.ToString("F2"));}yield return null;}
Log("max single-frame distance change="+maxjump.ToString("F0")+" m");Snap("95-cam-20Mt-t8");yield return new WaitForSecondsRealtime(6);Snap("96-cam-20Mt-t14");Log("alive="+(v!=null&&!v.packed)+" dist="+FlightCamera.fetch.Distance.ToString("F0"));Log("DONE");yield break;}
float waterH=File.Exists(dir+"wh.txt")?float.Parse(File.ReadAllText(dir+"wh.txt").Split(',')[0]):30f;float waterKt=File.Exists(dir+"wh.txt")?float.Parse(File.ReadAllText(dir+"wh.txt").Split(',')[1]):1000f;
if(stage=="13"){ // water blast diagnostics
SetOpt("chosen",true);SetOpt("enabled",true);GameEvents.onHideUI.Fire();
double la=v.latitude,lo=v.longitude+OffLon(la,6000);camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,0);camUp=25;look=500;yield return new WaitForSecondsRealtime(2);Snap("100-before");
Nuke(la,lo,waterH,waterKt,3000f,true);
for(int k=0;k<6;k++){yield return new WaitForSecondsRealtime(k==0?1:2);
 foreach(var w in FindObjectsOfType<MonoBehaviour>().Where(x=>x.GetType().Name=="NukeWaterWaves")){var t=w.GetType();Func<string,string> g=n=>{var f=t.GetField(n,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);return f==null?"?":Convert.ToString(f.GetValue(w));};Log("  waves component: waves="+g("waves")+" ring="+g("shockRing")+" A0="+g("A0")+" lambda="+g("lambda")+" cFront="+g("cFront")+" life="+g("life")+" rMax="+g("rMax")+" t="+g("t"));}
 Snap("101-water5Mt-"+k);}
Log("vessel alt now="+v.altitude.ToString("F1")+" situation="+v.situation);Log("DONE");yield break;}
float waterH2=waterH;
if(stage=="14"){ // tsunami arrival
SetOpt("chosen",true);SetOpt("enabled",true);GameEvents.onHideUI.Fire();
string[] wp=File.Exists(dir+"wd.txt")?File.ReadAllText(dir+"wd.txt").Trim().Split(','):new[]{"6000","12","300"};double la=v.latitude,lo=v.longitude+OffLon(la,double.Parse(wp[0]));camFree=false;filming=true;tgt=b.GetWorldSurfacePosition(la,lo,0);camUp=float.Parse(wp[1]);look=float.Parse(wp[2]);yield return new WaitForSecondsRealtime(2);
Nuke(la,lo,waterH,waterKt,3000f,true);float t0=Time.realtimeSinceStartup;double minA=99,maxA=-99;int shot=0;float[] when=wp.Length>3?Array.ConvertAll(wp[3].Split(' '),float.Parse):new float[]{30,60,80,90,100,110,125,150};
while(shot<when.Length){double a=v.altitude;if(a<minA)minA=a;if(a>maxA)maxA=a;if(Time.realtimeSinceStartup-t0>=when[shot]){Snap("110-tsunami-t"+when[shot]);Log("  t="+when[shot]+" vessel alt="+a.ToString("F1")+" range["+minA.ToString("F1")+","+maxA.ToString("F1")+"]");shot++;}yield return null;}
Log("vessel altitude excursion: "+minA.ToString("F1")+" .. "+maxA.ToString("F1")+" m");Log("DONE");yield break;}
if(stage=="B"){ // a nuclear round removed in flight must still land and go off (NukeBulletExpiry)
SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
var bda=AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="BDArmory");var pbT=bda.GetType("BDArmory.Bullets.PooledBullet");
var go=new GameObject("ClaudeFakeBullet");go.SetActive(false);var pb=go.AddComponent(pbT);go.SetActive(true);
Vector3d up=(v.CoMD-b.position).normalized;Vector3d east=Vector3d.Cross(new Vector3d(0,1,0),up).normalized;Vector3d pos=v.CoMD+up*400d;Vector3d vel=(east*0.7071+up*0.7071)*300d;
pbT.GetField("nuclear").SetValue(pb,true);pbT.GetField("tntMass").SetValue(pb,0.02f);pbT.GetField("hasDetonated").SetValue(pb,false);pbT.GetField("sourceVesselName").SetValue(pb,"Claude test");
pbT.GetProperty("currentPosition").SetValue(pb,(Vector3)pos,null);pbT.GetField("currentVelocity").SetValue(pb,(Vector3)vel);
var ex=T("NukeBulletExpiry");var args=new object[]{b,pos,vel,0d,0d,0d,0d};
bool ok=(bool)ex.GetMethod("PredictImpact",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,args);
double la=(double)args[3],lo=(double)args[4],tof=(double)args[6];Log("predicted ok="+ok+" lat="+la.ToString("F4")+" lon="+lo.ToString("F4")+" tof="+tof.ToString("F1")+" ground="+((double)args[5]).ToString("F1")+" from vessel lat="+v.latitude.ToString("F4")+" lon="+v.longitude.ToString("F4"));
camFree=false;filming=true;Free(la,lo,-1200,40,30);yield return new WaitForSecondsRealtime(2);Snap("B0-before");
try{pbT.GetMethod("KillBullet").Invoke(pb,null);}catch(Exception e){Log("KillBullet threw (a fake pooled bullet can): "+e.InnerException?.GetType().Name);}
Log("records after kill="+Records.Count);
yield return new WaitForSecondsRealtime((float)tof-3f);Snap("B1-just-before");
yield return new WaitForSecondsRealtime(3.8f);Snap("B2-burst");
yield return new WaitForSecondsRealtime(3f);Snap("B3-plus3");
yield return new WaitForSecondsRealtime(8f);Snap("B4-plus11");
Log("records after burst="+Records.Count);Log("DONE");yield break;}
if(stage=="W"){ // world damage: scars, cracks, quarried ground, stripped air. wd.txt: "killscale;fraction fraction ..." (fractions of the yield that wrecks the world)
SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
string[] wd=File.Exists(dir+"wd.txt")?File.ReadAllText(dir+"wd.txt").Trim().Split(';'):new[]{"0.001","0.03 0.09 0.3 0.5"};
var cur=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
cur.GetType().GetField("worldKillScale").SetValue(cur,float.Parse(wd[0]));cur.GetType().GetField("worldDamage").SetValue(cur,true);
var wdT=T("NukeWorldDamage");double la=v.latitude,lo=v.longitude+OffLon(v.latitude,6000);Log("threshold(kt) on "+b.name+" = "+Call(wdT,"Threshold",b));
Free(la,lo,-9000,2500,300);yield return new WaitForSecondsRealtime(3);Snap("w0-local-intact");
Free(la,lo,-2500000,1500000,0);yield return new WaitForSecondsRealtime(2);Snap("w0-far-intact");
int k=0;double acc=0;
foreach(var fs in wd[1].Split(' ')){double f=double.Parse(fs);acc+=f;k++;
 var mi=wdT.GetMethod("Add",SF);mi.Invoke(null,new object[]{b,la,lo,(float)(f*(double)Call(wdT,"Threshold",b)),true});
 Log("after +"+fs+" (total "+acc+"): "+Call(wdT,"Status",b));
 yield return new WaitForSecondsRealtime(6);
 Free(la,lo,-9000,2500,300);yield return new WaitForSecondsRealtime(2);Snap("w"+k+"-local");
 Free(la,lo,-30000,15000,0);yield return new WaitForSecondsRealtime(2);Snap("w"+k+"-mid");
 MapView.EnterMapView();yield return new WaitForSecondsRealtime(2);{var pc=PlanetariumCamera.fetch;pc.SetTarget(b.MapObject);pc.SetDistance(Mathf.Clamp((float)(b.Radius*ScaledSpace.InverseScaleFactor*3.2d),pc.minDistance,pc.maxDistance));pc.camPitch=0.3f;
 foreach(var hd in new[]{0f,2.1f,4.2f}){pc.camHdg=(float)(-lo*Math.PI/180d)+hd;yield return new WaitForSecondsRealtime(1.5f);Snap("w"+k+"-map"+hd.ToString("F0"));}}
 MapView.ExitMapView();yield return new WaitForSecondsRealtime(2);
 Free(la,lo,-300,40,100);yield return new WaitForSecondsRealtime(1);Snap("w"+k+"-ground");}
// wiggle the camera: the damage must stay locked to the ground / globe while it moves
Free(la,lo,-6000,1500,200);yield return new WaitForSecondsRealtime(2);
for(int wi=0;wi<10;wi++){camE=-6000+(wi%2==0?1:-1)*(wi*30);camU=1500+(wi%3)*40;yield return null;yield return null;Snap("wig-ground-"+wi);}
MapView.EnterMapView();yield return new WaitForSecondsRealtime(2);{var pw=PlanetariumCamera.fetch;pw.SetTarget(b.MapObject);pw.SetDistance(Mathf.Clamp((float)(b.Radius*ScaledSpace.InverseScaleFactor*3.2d),pw.minDistance,pw.maxDistance));pw.camPitch=0.3f;
for(int wi=0;wi<10;wi++){pw.camHdg+=0.05f;pw.camPitch=0.3f+0.05f*Mathf.Sin(wi);yield return null;yield return null;Snap("wig-map-"+wi);}}
Log("WDONE");Log("DONE");yield break;}
if(stage=="MUN"){ // moon breakup: shatter the Mun, film it in map view, then jump ahead to watch the ring settle
SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
var cur2=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
cur2.GetType().GetField("worldDamage").SetValue(cur2,true);
var mun=FlightGlobals.Bodies.Find(x=>x.bodyName=="Mun");var kerb=mun.referenceBody;var wdT2=T("NukeWorldDamage");
Log("Mun threshold(kt)="+Call(wdT2,"Threshold",mun)+" canshatter="+Call(wdT2,"CanShatter",mun));
MapView.EnterMapView();yield return new WaitForSecondsRealtime(3);
var pc=PlanetariumCamera.fetch;pc.SetTarget(mun.MapObject);pc.SetDistance(Mathf.Clamp((float)(mun.Radius*ScaledSpace.InverseScaleFactor*5d),pc.minDistance,pc.maxDistance));
yield return new WaitForSecondsRealtime(3);Snap("m0-intact");
double ut0=Planetarium.GetUniversalTime();
wdT2.GetMethod("Add",SF).Invoke(null,new object[]{mun,0.0,0.0,(float)(1.02*(double)Call(wdT2,"Threshold",mun)),true});
Log("shatter triggered; status: "+Call(wdT2,"Status",mun));
foreach(var dt in new[]{1.0,1.5,1.5,2.0,3.0,5.0,8.0,12.0,15.0}){yield return new WaitForSecondsRealtime((float)dt);Snap("m1-t"+(Planetarium.GetUniversalTime()-ut0).ToString("F0"));}
// ring: look at Kerbin from far out, jumping game time
pc.SetTarget(kerb.MapObject);pc.SetDistance(Mathf.Clamp((float)(mun.orbit.semiMajorAxis*ScaledSpace.InverseScaleFactor*3.0),pc.minDistance,pc.maxDistance));pc.camPitch=0.45f;
foreach(var days in new[]{0.0,1.0,5.0,20.0,45.0,90.0}){Planetarium.SetUniversalTime(ut0+days*21600.0+60.0);yield return new WaitForSecondsRealtime(3);Snap("m2-day"+days.ToString("F0"));}
pc.SetDistance(Mathf.Clamp((float)(mun.orbit.semiMajorAxis*ScaledSpace.InverseScaleFactor*0.45),pc.minDistance,pc.maxDistance));pc.camPitch=0.12f;yield return new WaitForSecondsRealtime(3);Snap("m3-ring-close");
Log("MDONE");Log("DONE");yield break;}
if(stage=="ODIN"){ // fire the O.D.I.N railgun at the bodies listed in odin.txt ("Body lat lon kt"), filming flight and map views
SetOpt("chosen",true);SetOpt("enabled",true);
var curO=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
curO.GetType().GetField("worldDamage").SetValue(curO,true);
var gun=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gun==null){Log("FAIL no railgun module");yield break;}
var asmO=gun.GetType().Assembly;var ttO=asmO.GetType("BDNukes.StrikeTarget");var aimerO=asmO.GetType("BDNukes.IStrikeAimer");var weaponO=asmO.GetType("BDNukes.IStrikeWeapon");
var yf=gun.GetType().GetField("yieldOverrideKt",BindingFlags.NonPublic|BindingFlags.Instance);var rdy=gun.GetType().GetProperty("IsReady",BindingFlags.NonPublic|BindingFlags.Instance);
var aimAtO=aimerO.GetMethod("AimAt");int shot=0;
Log("O.D.I.N on "+v.mainBody.name+" alt="+v.altitude.ToString("F0"));yield return new WaitForSecondsRealtime(3);Snap("o0-station");
foreach(var line in File.ReadAllLines(dir+"odin.txt")){var pr=line.Split(' ');if(pr.Length<4)continue;shot++;
var tb=FlightGlobals.Bodies.Find(x=>x.bodyName==pr[0]);if(tb==null){Log("no body "+pr[0]);continue;}
object target=Activator.CreateInstance(ttO);ttO.GetField("body").SetValue(target,tb);ttO.GetField("lat").SetValue(target,double.Parse(pr[1]));ttO.GetField("lon").SetValue(target,double.Parse(pr[2]));ttO.GetField("name").SetValue(target,"ODIN-"+pr[0]);
object[] reach={target,null,0d};bool okR=(bool)weaponO.GetMethod("CanReach").Invoke(gun,reach);Log("TARGET "+pr[0]+" "+pr[3]+" kt CanReach="+okR+" "+reach[1]);if(!okR)continue;
float w0=Time.realtimeSinceStartup;while(!(bool)rdy.GetValue(gun,null)&&Time.realtimeSinceStartup-w0<120)yield return null;
if(MapView.MapIsEnabled){MapView.ExitMapView();yield return new WaitForSecondsRealtime(2);}
FlightCamera.fetch.SetTargetVessel(v);FlightCamera.fetch.SetDistance(80);
w0=Time.realtimeSinceStartup;while(true){aimAtO.Invoke(gun,new object[]{target});if((bool)aimerO.GetProperty("Aiming").GetValue(gun,null))break;if(Time.realtimeSinceStartup-w0>150){Log("aim timeout");break;}yield return null;}
Snap("o"+shot+"-"+pr[0]+"-aligned");yf.SetValue(gun,float.Parse(pr[3]));
object[] launch={target,null};weaponO.GetMethod("Launch").Invoke(gun,launch);Log("Launch: "+launch[1]);
int fi=0;foreach(var dt in new[]{0.5f,1f,1f,1.5f,2f,3f}){yield return new WaitForSecondsRealtime(dt);Snap("o"+shot+"-"+pr[0]+"-fire-"+Time.frameCount);
if(++fi==4&&File.Exists(dir+"bisect.txt")){var nsT=T("NukeSettings");var curB=nsT.GetProperty("Current",SF)!=null?nsT.GetProperty("Current",SF).GetValue(null,null):nsT.GetField("Current",SF).GetValue(null);var dvF=curB.GetType().GetField("distantView");
dvF.SetValue(curB,false);yield return new WaitForSecondsRealtime(0.4f);Snap("o"+shot+"-bisect-distant-OFF");dvF.SetValue(curB,true);yield return new WaitForSecondsRealtime(0.4f);Snap("o"+shot+"-bisect-distant-ON");}}
MapView.EnterMapView();yield return new WaitForSecondsRealtime(2);var pcO=PlanetariumCamera.fetch;pcO.SetTarget(tb.MapObject);pcO.SetDistance(Mathf.Clamp((float)(tb.Radius*ScaledSpace.InverseScaleFactor*4d),pcO.minDistance,pcO.maxDistance));
foreach(var dt in new[]{2f,3f,4f,6f}){yield return new WaitForSecondsRealtime(dt);Snap("o"+shot+"-"+pr[0]+"-map-"+Time.frameCount);}
Log("shot "+shot+" done: "+Call(T("NukeWorldDamage"),"Status",tb));}
Log("DONE");yield break;}
if(stage=="CAMDEATH"){ // a blast destroys the active vessel while the cinematic camera is on: does the camera stay sane?
SetOpt("chosen",true);SetOpt("enabled",true);
var curC=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
curC.GetType().GetField("cinematicCamera").SetValue(curC,true);curC.GetType().GetField("cinematicCameraCrewed").SetValue(curC,true);
var fcC=FlightCamera.fetch;fcC.SetTargetVessel(v);fcC.SetDistance(25);yield return new WaitForSecondsRealtime(3);
Vector3d p0=v.GetWorldPos3D();Log("CAMDEATH vessel="+v.vesselName+" parts="+v.parts.Count+" camDist="+fcC.Distance.ToString("F0")+" mode="+fcC.mode);
double laC=v.latitude,loC=v.longitude;Nuke(laC+0.002,loC,350f,float.Parse(File.Exists(dir+"wd.txt")?File.ReadAllText(dir+"wd.txt").Trim():"50"));
float tc0=Time.realtimeSinceStartup;int kk=0;float maxJump=0f;Vector3 lastPos=fcC.transform.position;
while(Time.realtimeSinceStartup-tc0<25f){yield return new WaitForSecondsRealtime(0.25f);var av=FlightGlobals.ActiveVessel;kk++;
 Vector3 cp=fcC.transform.position;float jump=(cp-lastPos).magnitude;lastPos=cp;if(jump>maxJump)maxJump=jump;
 double fromBurst=av!=null?(double)Vector3d.Distance(av.GetWorldPos3D(),(Vector3d)cp):-1;
 Log("CAMDEATH t="+(Time.realtimeSinceStartup-tc0).ToString("F2")+" active="+(av!=null?av.vesselName:"none")+" camDist="+fcC.Distance.ToString("F0")+" mode="+fcC.mode+" tgtMode="+fcC.targetMode+" camToVessel="+fromBurst.ToString("F0")+" jump="+jump.ToString("F0")+" camAlt="+FlightGlobals.currentMainBody.GetAltitude(cp).ToString("F0"));
 if(kk==4||kk==12||kk==24||kk==44||kk==80)Snap("camdeath-"+kk);}
Log("CAMDEATH maxJump="+maxJump.ToString("F0")+" finalCamAlt="+FlightGlobals.currentMainBody.GetAltitude(fcC.transform.position).ToString("F0"));Log("DONE");yield break;}
if(stage=="SNOWFLICK"){ // nuclear winter snow blanket: count tile pops and compare consecutive frames, old behaviour vs the fix
SetOpt("chosen",true);SetOpt("enabled",true);SetOpt("weather",true);SetOpt("snow",true);
var am0=T("NukeAftermath");double la0=v.latitude,lo0=v.longitude+OffLon(v.latitude,6000);var rnd0=new System.Random(11);
for(int i=0;i<60;i++){double la=la0+(rnd0.NextDouble()-.5)*0.08,lo=lo0+(rnd0.NextDouble()-.5)*0.08;var w=(Vector3)b.GetWorldSurfacePosition(la,lo,b.TerrainAltitude(la,lo,true)+400f);Call(am0,"Record",b,w,100000f,0f);}
yield return new WaitForSecondsRealtime(2);Log("SNOW winter="+Winter()+" records="+Records.Count);
var scT=T("SnowCover");var legF=scT.GetField("Legacy",BindingFlags.NonPublic|BindingFlags.Static);
Func<string,int> gi=n=>(int)scT.GetField(n,BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
foreach(var view in new[]{"ground","aerial"}){
 if(view=="ground")Free(la0,lo0,-300,6,150);else Free(la0,lo0,-2000,700,-1500);
 foreach(var legacy in new[]{true,false}){
  legF.SetValue(null,legacy);yield return new WaitForSecondsRealtime(6);
  int b0=gi("StatBuilt"),d0=gi("StatDropped"),mn=99999,mx=0,pops=0,prev=-1,fr=0;float t0=Time.realtimeSinceStartup;
  while(Time.realtimeSinceStartup-t0<20f){int dr=gi("StatDrawn");if(dr<mn)mn=dr;if(dr>mx)mx=dr;if(prev>=0&&Math.Abs(dr-prev)>3)pops++;prev=dr;fr++;yield return null;}
  // consecutive screenshots of a static view: how many ground pixels change strongly
  double sum=0;int pairs=0;Texture2D last=null;
  for(int k=0;k<8;k++){yield return new WaitForEndOfFrame();var tex=ScreenCapture.CaptureScreenshotAsTexture();
   if(last!=null){var a=last.GetPixels32();var c=tex.GetPixels32();int w=tex.width,h=tex.height,diff=0,cnt=0;for(int y=h/2;y<h;y+=3)for(int x=0;x<w;x+=3){var pa=a[y*w+x];var pc=c[y*w+x];cnt++;if(Math.Abs(pa.r-pc.r)+Math.Abs(pa.g-pc.g)+Math.Abs(pa.b-pc.b)>60)diff++;}sum+=(double)diff/cnt;pairs++;UnityEngine.Object.Destroy(last);}
   last=tex;for(int q=0;q<20;q++)yield return null;}
  Log("SNOW "+view+" legacy="+legacy+" drawn min/max="+mn+"/"+mx+" pops="+pops+" frames="+fr+" built="+(gi("StatBuilt")-b0)+" dropped="+(gi("StatDropped")-d0)+" changedPixels="+(sum/Math.Max(1,pairs)).ToString("P2"));
  Snap("snow-"+view+(legacy?"-legacy":"-fixed"));}}
Log("DONE");yield break;}
if(stage=="PARITY"){ // release parity: everything the trailer shows, done the way a player gets it (no capture mode, no scripted cameras, no test overrides)
SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
void Chk(string n,bool ok,string d){Log("PARITY "+n+" "+(ok?"PASS":"FAIL")+" "+d);}
var curP=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
curP.GetType().GetField("worldDamage").SetValue(curP,true);
Log("PARITY settings worldDamage=true directorMode="+curP.GetType().GetField("directorMode").GetValue(curP)+" persistentClouds="+curP.GetType().GetField("persistentClouds").GetValue(curP)+" blastAlert="+curP.GetType().GetField("blastAlert").GetValue(curP)+" radiationWaves="+curP.GetType().GetField("showRadiationWaves").GetValue(curP)+" volume="+curP.GetType().GetField("volume").GetValue(curP));
var gunP=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gunP==null){Log("FAIL no railgun");yield break;}
var gtP=gunP.GetType();var asmP=gtP.Assembly;
var BF=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
// sound effects
var fsP=(string)gtP.GetField("fireSound",BF).GetValue(gunP);Chk("sfx.railgun-fireSound",fsP=="BDNukes/Sounds/bdnukes_railgun_thud",fsP);
foreach(var cn in new[]{"bdnukes_railgun_thud","bdnukes_mun_rupture","bdnukes_mun_crackle"}){var clipP=GameDatabase.Instance.GetAudioClip("BDNukes/Sounds/"+cn);Chk("sfx.clip-loads."+cn,clipP!=null&&clipP.length>2f&&clipP.channels==2,clipP==null?"null":clipP.length.ToString("F2")+"s ch="+clipP.channels+" hz="+clipP.frequency);}
var sfxP=(AudioSource)gtP.GetField("sfx",BF).GetValue(gunP);Chk("sfx.railgun-source-clip",sfxP!=null&&sfxP.clip!=null&&sfxP.clip.name.Contains("railgun_thud"),sfxP==null||sfxP.clip==null?"none":sfxP.clip.name);
// the shot as a player fires it: the part's own yield list, no override
var valsP=(float[])gtP.GetField("values",BF).GetValue(gunP);Chk("yield.list-reaches-1Tt",valsP!=null&&valsP.Length>0&&valsP[valsP.Length-1]>=1e9f,valsP==null?"null":string.Join(",",valsP));
gtP.GetField("yieldIndex",BF).SetValue(gunP,valsP.Length-1);gtP.GetField("yieldOverrideKt",BF).SetValue(gunP,0f);
var ttP=asmP.GetType("BDNukes.StrikeTarget");var aimerP=asmP.GetType("BDNukes.IStrikeAimer");var weaponP=asmP.GetType("BDNukes.IStrikeWeapon");
var munP=FlightGlobals.Bodies.Find(x=>x.bodyName=="Mun");var kerbP=munP.referenceBody;var wdP=T("NukeWorldDamage");
foreach(var bb0 in FlightGlobals.Bodies)try{wdP.GetMethod("Reset",SF).Invoke(null,new object[]{bb0});}catch{}
object tgtP=Activator.CreateInstance(ttP);ttP.GetField("body").SetValue(tgtP,munP);ttP.GetField("lat").SetValue(tgtP,0d);ttP.GetField("lon").SetValue(tgtP,0d);ttP.GetField("name").SetValue(tgtP,"Mun");
object[] reachP={tgtP,null,0d};bool okP=(bool)weaponP.GetMethod("CanReach").Invoke(gunP,reachP);Chk("strike.can-reach-mun",okP,""+reachP[1]);
var mdP=T("NukeMoonDebris");
yield return new WaitForSecondsRealtime(3);Snap("p0-station");
float awP=Time.realtimeSinceStartup;var aimAtP=aimerP.GetMethod("AimAt");
while(true){aimAtP.Invoke(gunP,new object[]{tgtP});if((bool)aimerP.GetProperty("Aiming").GetValue(gunP,null))break;if(Time.realtimeSinceStartup-awP>150){Log("aim timeout");break;}yield return null;}
double utL=Planetarium.GetUniversalTime();float rtL=Time.realtimeSinceStartup;
object[] lauP={tgtP,null};weaponP.GetMethod("Launch").Invoke(gunP,lauP);Log("PARITY launch: "+lauP[1]+" yield="+gtP.GetProperty("Yield",BF).GetValue(gunP,null));
Chk("yield.player-selection-is-1Tt",Convert.ToSingle(gtP.GetProperty("Yield",BF).GetValue(gunP,null))>=1e9f,"");
var recA=new object[]{"Mun",null};bool hit=false;int sn=0;
while(Time.realtimeSinceStartup-rtL<150){yield return new WaitForSecondsRealtime(1f);if(++sn%4==0)Snap("p1-beam-"+sn);if((bool)wdP.GetMethod("TryGet",SF).Invoke(null,recA)){hit=true;break;}}
double utH=Planetarium.GetUniversalTime();Chk("strike.hit-reaches-mun",hit,"after "+(utH-utL).ToString("F1")+" s of game time (real "+(Time.realtimeSinceStartup-rtL).ToString("F1")+")");
Log("PARITY status after hit: "+Call(wdP,"Status",munP)+" threshold(kt)="+Call(wdP,"Threshold",munP));
var recO=recA[1];double shUT=hit?Convert.ToDouble(recO.GetType().GetField("shatterUT").GetValue(recO)):0d;Chk("world.shattered",hit&&shUT>0d,"shatterUT="+shUT.ToString("F1"));
int r0=(int)mdP.GetField("RuptureSoundsPlayed",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
foreach(var dt in new[]{1f,2f,3f,5f,8f}){yield return new WaitForSecondsRealtime(dt);Snap("p2-hit+"+(Planetarium.GetUniversalTime()-utH).ToString("F0"));}
int ru=(int)mdP.GetField("RuptureSoundsPlayed",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null),cr=(int)mdP.GetField("CrackleSoundsPlayed",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
Chk("sfx.rupture-played-once",ru-r0==1||ru==1,"count="+ru);Chk("sfx.crackle-played-once",cr==1,"count="+cr);
yield return new WaitForEndOfFrame();bool anyR=munP.scaledBody!=null&&munP.scaledBody.GetComponentsInChildren<Renderer>().Any(x=>x.enabled);Chk("moon.real-body-hidden-after-rupture",!anyR,"enabled renderers="+(munP.scaledBody!=null?string.Join(";",munP.scaledBody.GetComponentsInChildren<Renderer>().Where(x=>x.enabled).Select(x=>x.name+"/"+x.GetType().Name+"/"+(x.sharedMaterial!=null?x.sharedMaterial.shader.name:"-"))):"none"));
// the ring at player time scales: jump ahead as time warp would
MapView.EnterMapView();yield return new WaitForSecondsRealtime(3);var pcP=PlanetariumCamera.fetch;pcP.SetTarget(kerbP.MapObject);pcP.SetDistance(Mathf.Clamp((float)(munP.orbit.semiMajorAxis*ScaledSpace.InverseScaleFactor*3.0),pcP.minDistance,pcP.maxDistance));pcP.camPitch=0.45f;
foreach(var days in new[]{1.0,20.0,46.0}){Planetarium.SetUniversalTime(utH+days*21600.0+60.0);yield return new WaitForSecondsRealtime(3);Snap("p3-ring-day"+days.ToString("F0"));}
var getF=mdP.GetMethod("Get",BindingFlags.NonPublic|BindingFlags.Static);try{var fld=getF.Invoke(null,new object[]{munP,recO});Chk("ring.rocks-orbiting",fld!=null&&Convert.ToInt32(fld.GetType().GetField("n").GetValue(fld))>=1000,fld==null?"null":"n="+fld.GetType().GetField("n").GetValue(fld));}catch(Exception e){Chk("ring.rocks-orbiting",false,e.Message);}
int nRest=(int)wdP.GetMethod("RestoreAll",SF).Invoke(null,null);yield return new WaitForSecondsRealtime(2);yield return new WaitForEndOfFrame();
Chk("restore.all-worlds",nRest>=1&&!(bool)wdP.GetMethod("TryGet",SF).Invoke(null,new object[]{"Mun",null})&&munP.scaledBody.GetComponentsInChildren<Renderer>().Any(x=>x.enabled),"restored="+nRest+" mun renderers on="+munP.scaledBody.GetComponentsInChildren<Renderer>().Count(x=>x.enabled)+" status="+Call(wdP,"Status",munP));
MapView.ExitMapView();yield return new WaitForSecondsRealtime(2);Snap("p4-after-restore");
Log("DONE");yield break;}
if(stage=="BAKED"){ // baked N-body moon debris vs the analytic rocks: how it looks (screenshots) and what it costs (frame time, CPU ms inside the draw)
SetOpt("chosen",true);SetOpt("enabled",true);Wipe();
var curB=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
curB.GetType().GetField("worldDamage").SetValue(curB,true);
var gunB=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gunB==null){Log("FAIL no railgun");yield break;}
var gtB=gunB.GetType();var asmB=gtB.Assembly;var BFB=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;var SFB=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
var valsB=(float[])gtB.GetField("values",BFB).GetValue(gunB);gtB.GetField("yieldIndex",BFB).SetValue(gunB,valsB.Length-1);gtB.GetField("yieldOverrideKt",BFB).SetValue(gunB,0f);
var ttB=asmB.GetType("BDNukes.StrikeTarget");var aimerB=asmB.GetType("BDNukes.IStrikeAimer");var weaponB=asmB.GetType("BDNukes.IStrikeWeapon");
var munB=FlightGlobals.Bodies.Find(x=>x.bodyName=="Mun");var kerbB=munB.referenceBody;var wdB=T("NukeWorldDamage");var bdB=T("NukeBakedDebris");
object tgtB=Activator.CreateInstance(ttB);ttB.GetField("body").SetValue(tgtB,munB);ttB.GetField("lat").SetValue(tgtB,0d);ttB.GetField("lon").SetValue(tgtB,0d);ttB.GetField("name").SetValue(tgtB,"Mun");
string FS(List<float> l){if(l.Count==0)return "none";var c=new List<float>(l);c.Sort();double sm=0;foreach(var x in c)sm+=x;return "n="+c.Count+" avg="+(sm/c.Count*1000).ToString("F1")+"ms p95="+(c[(int)(c.Count*0.95)]*1000).ToString("F1")+"ms max="+(c[c.Count-1]*1000).ToString("F1")+"ms";}
Log("BAKED exists(Mun)="+bdB.GetMethod("Exists",SFB).Invoke(null,new object[]{"Mun"})+" wanted="+bdB.GetProperty("Wanted",SFB).GetValue(null,null)+" computeShaders="+SystemInfo.supportsComputeShaders+" gpu="+SystemInfo.graphicsDeviceName);
string modeB=File.Exists(dir+"wd.txt")?File.ReadAllText(dir+"wd.txt").Trim():"baked";   // wd.txt: "baked" or "analytic", one mode per launch (a second shot would have no line to the Mun after the time jumps)
foreach(var useBake in new[]{modeB!="analytic"}){
string tag=useBake?"baked":"analytic";
curB.GetType().GetField("bakedDebris").SetValue(curB,useBake);
foreach(var bb0 in FlightGlobals.Bodies)try{wdB.GetMethod("Reset",SF).Invoke(null,new object[]{bb0});}catch{}
yield return new WaitForSecondsRealtime(useBake?2f:35f);   // the second shot waits out the railgun recharge
var fb=new List<float>();float tb0=Time.realtimeSinceStartup;while(Time.realtimeSinceStartup-tb0<4){yield return null;fb.Add(Time.unscaledDeltaTime);}
Log("BAKED "+tag+" baseline (Mun intact) "+FS(fb));
float awB=Time.realtimeSinceStartup;var aimAtB=aimerB.GetMethod("AimAt");
while(true){aimAtB.Invoke(gunB,new object[]{tgtB});if((bool)aimerB.GetProperty("Aiming").GetValue(gunB,null))break;if(Time.realtimeSinceStartup-awB>150){Log("aim timeout");break;}yield return null;}
float rtB=Time.realtimeSinceStartup;object[] lauB={tgtB,null};weaponB.GetMethod("Launch").Invoke(gunB,lauB);Log("BAKED "+tag+" launch: "+lauB[1]);
var recB=new object[]{"Mun",null};bool hitB=false;
while(Time.realtimeSinceStartup-rtB<150){yield return new WaitForSecondsRealtime(0.5f);if((bool)wdB.GetMethod("TryGet",SF).Invoke(null,recB)){hitB=true;break;}}
double utHB=Planetarium.GetUniversalTime();Log("BAKED "+tag+" hit="+hitB+" status="+Call(wdB,"Status",munB));if(!hitB)yield break;
MapView.EnterMapView();yield return new WaitForSecondsRealtime(1.0f);var pcB=PlanetariumCamera.fetch;pcB.SetTarget(munB.MapObject);pcB.SetDistance(Mathf.Clamp((float)(munB.Radius*ScaledSpace.InverseScaleFactor*3.2),pcB.minDistance,pcB.maxDistance));pcB.camPitch=0.35f;
fb.Clear();float twB=Time.realtimeSinceStartup;int snB=0;float nextSnap=0.5f;bool wideB=false;
while(Time.realtimeSinceStartup-twB<16){yield return null;fb.Add(Time.unscaledDeltaTime);float el=Time.realtimeSinceStartup-twB;if(!wideB&&el>=8f){wideB=true;pcB.SetDistance(Mathf.Clamp((float)(munB.Radius*ScaledSpace.InverseScaleFactor*7.0),pcB.minDistance,pcB.maxDistance));}if(el>=nextSnap){snB++;Snap(tag+"-break"+snB);nextSnap+=el<8f?1f:2f;}}
Log("BAKED "+tag+" breakup(16s) "+FS(fb)+" | "+bdB.GetField("LastStatus",SFB).GetValue(null)+" fragments="+bdB.GetField("ActiveFragments",SFB).GetValue(null));
foreach(var days in new[]{0.5,2.0,5.0,12.0,20.0,46.0}){Planetarium.SetUniversalTime(utHB+days*21600.0+60.0);pcB.SetTarget(kerbB.MapObject);pcB.SetDistance(Mathf.Clamp(1100f,pcB.minDistance,pcB.maxDistance));pcB.camPitch=0.55f;yield return new WaitForSecondsRealtime(1.0f);pcB.SetTarget(kerbB.MapObject);pcB.SetDistance(Mathf.Clamp(1100f,pcB.minDistance,pcB.maxDistance));yield return new WaitForSecondsRealtime(0.5f);fb.Clear();float tr=Time.realtimeSinceStartup;while(Time.realtimeSinceStartup-tr<3){yield return null;fb.Add(Time.unscaledDeltaTime);}Snap(tag+"-ring-day"+days.ToString("F1"));Log("BAKED "+tag+" ring day "+days.ToString("F1")+" frames "+FS(fb)+" | "+bdB.GetField("LastStatus",SFB).GetValue(null));}
if(useBake){int dr=(int)bdB.GetField("Draws",SFB).GetValue(null);double tot=(double)bdB.GetField("TotalDrawMs",SFB).GetValue(null),worst=(double)bdB.GetField("WorstDrawMs",SFB).GetValue(null);Log("BAKED draw-call CPU: avg="+(dr>0?tot/dr:0).ToString("F3")+"ms worst="+worst.ToString("F3")+"ms over "+dr+" frames");}
int nRB=(int)wdB.GetMethod("RestoreAll",SF).Invoke(null,null);MapView.ExitMapView();yield return new WaitForSecondsRealtime(3);
}
Log("DONE");yield break;}
if(stage=="TRAILER"){ // 30 s cinematic: O.D.I.N charges and fires, the beam crosses to the Mun, the Mun shatters, the debris forms a ring. Writes ClaudeTest/trailer/fNNNN.jpg at a fixed 30 fps.
SetOpt("chosen",true);SetOpt("enabled",true);
var curT=T("NukeSettings").GetProperty("Current",SF)!=null?T("NukeSettings").GetProperty("Current",SF).GetValue(null,null):T("NukeSettings").GetField("Current",SF).GetValue(null);
curT.GetType().GetField("showRadiationWaves").SetValue(curT,false);curT.GetType().GetField("showRadiationOverlays").SetValue(curT,false);curT.GetType().GetField("showRadiationBelts").SetValue(curT,false);
curT.GetType().GetField("worldDamage").SetValue(curT,true);curT.GetType().GetField("paceFarShots").SetValue(curT,true);curT.GetType().GetField("blastAlert").SetValue(curT,false);
curT.GetType().GetField("directorMode").SetValue(curT,false);curT.GetType().GetField("persistentClouds").SetValue(curT,false);
var gunT=v.parts.SelectMany(p=>p.Modules.Cast<PartModule>()).FirstOrDefault(x=>x.GetType().Name=="ModuleNukeRailgun");if(gunT==null){Log("FAIL no railgun");yield break;}
var asmT=gunT.GetType().Assembly;var ttT=asmT.GetType("BDNukes.StrikeTarget");var aimerT=asmT.GetType("BDNukes.IStrikeAimer");var weaponT=asmT.GetType("BDNukes.IStrikeWeapon");
var yfT=gunT.GetType().GetField("yieldOverrideKt",BindingFlags.NonPublic|BindingFlags.Instance);
var mun=FlightGlobals.Bodies.Find(x=>x.bodyName=="Mun");var kerb=mun.referenceBody;
object tgtT=Activator.CreateInstance(ttT);ttT.GetField("body").SetValue(tgtT,mun);ttT.GetField("lat").SetValue(tgtT,0d);ttT.GetField("lon").SetValue(tgtT,0d);ttT.GetField("name").SetValue(tgtT,"Mun");
Wipe();foreach(var bb0 in FlightGlobals.Bodies)try{T("NukeWorldDamage").GetMethod("Reset",SF).Invoke(null,new object[]{bb0});}catch{}   // no leftover clouds, alert markers or damage from earlier tests
GameEvents.onHideUI.Fire();foreach(var c in FindObjectsOfType<Canvas>())if(c.renderMode!=RenderMode.WorldSpace)c.enabled=false;
FlightCamera.fetch.SetTargetVessel(v);FlightCamera.fetch.SetDistance(60);TimeWarp.SetRate(0,true);
foreach(var vv in FlightGlobals.Vessels)try{vv.orbitRenderer.drawMode=OrbitRenderer.DrawMode.OFF;}catch{}
foreach(var bb in FlightGlobals.Bodies)try{bb.orbitDriver.Renderer.drawMode=OrbitRenderer.DrawMode.OFF;}catch{}
var aimAtT=aimerT.GetMethod("AimAt");float aw=Time.realtimeSinceStartup;
while(true){aimAtT.Invoke(gunT,new object[]{tgtT});if((bool)aimerT.GetProperty("Aiming").GetValue(gunT,null))break;if(Time.realtimeSinceStartup-aw>150){Log("aim timeout");break;}yield return null;}
var mzT=gunT.part.FindModelTransform("muzzle");if(mzT==null)mzT=gunT.part.transform;
System.IO.Directory.CreateDirectory(dir+"trailer");Time.captureFramerate=30;int fr=0;float cu=0f;
// Edit points are first included frames. Settle the camera at the two cuts after rupture.
const int LaunchFrame=60, Ignition=LaunchFrame+60, Contact=Ignition+180, Break=Contact+75;
const int ShoulderCut=105, BeamCut=165, ReturnCut=465, DriftRamp=540, WideCut=630, Spread=720, Hold=810, End=900;
const int BreakupSeed=210071;
const float EstablishFar=41f, EstablishNear=34f, ShoulderBack=48f, ReturnBack=272f, ReturnSide=16.2f;
const float ArrivalBack=3.25f, ArrivalSide=1.85f, ArrivalFov=44f, BurstPullback=1.36f;
const float ReturnFov=4.0f, EndFov=7.15f, ReturnAim=0.25f;
const float WideDistance=3.15f, WidePitch=22f, WideFov=29f, WideYaw=14f;
const float FirstDay=0.8f, WrapDay=8f, LastDay=46f;
var captureAge=T("NukeMoonDebris").GetField("CaptureAge",SF);
float Ease(float x)=>Mathf.SmoothStep(0f,1f,Mathf.Clamp01(x));
float L(float a,float z)=>Mathf.Lerp(a,z,Ease(cu));
Vector3 UpV()=>((Vector3)(v.GetWorldPos3D()-kerb.position)).normalized;
Vector3 Dir()=>((Vector3)(mun.position-(Vector3d)mzT.position)).normalized;
Vector3 SunDir()=>((Vector3)(Planetarium.fetch.Sun.position-kerb.position)).normalized;
Vector3 SC()=>ScaledSpace.LocalToScaledSpace(mun.position);
float R=(float)(mun.Radius*ScaledSpace.InverseScaleFactor), sma=(float)(mun.orbit.semiMajorAxis*ScaledSpace.InverseScaleFactor);
var tryFocus=T("NukeMoonDebris").GetMethod("TryFocus",SF);
Vector3 Focus(){
 var args=new object[]{mun,null};
 return (bool)tryFocus.Invoke(null,args)?(Vector3)args[1]:SC();
}
var fcT=FlightCamera.fetch;
var scaledT=ScaledCamera.Instance.cam;
var localT=fcT.cameras.Concat(new[]{fcT.mainCamera}).Where(x=>x!=null&&x!=scaledT).Distinct().ToArray();
var masksT=localT.Select(x=>x.cullingMask).ToArray();
var fovsT=localT.Select(x=>x.fieldOfView).ToArray();
float scaledFov=scaledT.fieldOfView;
void Lens(float fov,bool remote){
 for(int j=0;j<localT.Length;j++){
  localT[j].cullingMask=remote?0:masksT[j];
  localT[j].fieldOfView=fov;
 }
 scaledT.fieldOfView=fov;
}
void LocalPose(Vector3 pos,Quaternion rot,float fov){
 Lens(fov,false);
 fcT.transform.SetPositionAndRotation(pos,rot);
 fcT.mainCamera.transform.SetPositionAndRotation(pos,rot);
 scaledT.transform.SetPositionAndRotation(ScaledSpace.LocalToScaledSpace((Vector3d)pos),rot);
}
void FarPose(Vector3 pos,Quaternion rot,float fov){
 // Keep the vessel and the physics camera local. Only the far flight pass
 // moves along the light path. No planetarium, orbit icons or map transition.
 Lens(fov,true);
 fcT.transform.rotation=rot;
 fcT.mainCamera.transform.rotation=rot;
 scaledT.transform.SetPositionAndRotation(pos,rot);
}

// Keep the flight world at normal speed for the wide. Sample the orbital
// simulation at successive ages without whipping the sky around Kerbin.
double Rate(int frame)=>frame<WideCut?Mathf.Lerp(1f,4f,Ease((frame-DriftRamp)/60f)):1d;
void RingAge(){
 float day;
 if(fr<Spread)day=Mathf.Lerp(FirstDay,WrapDay,(fr-WideCut)/(float)(Spread-WideCut));
 else{
  float t=Mathf.Clamp01((fr-Spread)/(float)(Hold-Spread));
  float slope=(WrapDay-FirstDay)*(Hold-Spread)/(Spread-WideCut);
  day=Mathf.Lerp(WrapDay,LastDay,Ease(t))+slope*t*(1f-t)*(1f-t);
 }
 captureAge.SetValue(null,day*21600d);
}
IEnumerator Seg(int n,Action each,int warm=0){for(int w=0;w<warm;w++){cu=0f;hideLinesNow();each();yield return null;}for(int i=0;i<n;i++){cu=n>1?(float)i/(n-1):1f;
 if(fr==LaunchFrame){object[] lau={tgtT,null};yfT.SetValue(gunT,1e9f);weaponT.GetMethod("Launch").Invoke(gunT,lau);Log("Launch: "+lau[1]);}
 if(fr>=DriftRamp){double rate=Rate(fr);Planetarium.SetUniversalTime(Planetarium.GetUniversalTime()+(rate-1.0)/30.0);}
 hideLinesNow();each();if(fr%30==0){try{var sc=ScaledCamera.Instance.cam;var vp=sc.WorldToViewportPoint(ScaledSpace.LocalToScaledSpace(mun.position));Log("  f"+fr+" mun viewport="+vp.x.ToString("F2")+","+vp.y.ToString("F2")+" z="+(vp.z>0?"front":"behind")+" fov="+sc.fieldOfView.ToString("F1"));}catch{}}yield return new WaitForEndOfFrame();var tx=ScreenCapture.CaptureScreenshotAsTexture();File.WriteAllBytes(dir+"trailer/f"+fr.ToString("D4")+".jpg",tx.EncodeToJPG(93));Destroy(tx);fr++;}}
// A. Hold the bright side against Kerbin. Let the muzzle, not a camera orbit,
// supply the motion. Add a small white core just clear of the barrel lip.
var flareT=new Mesh();
flareT.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(1,1,0),new Vector3(-1,1,0)};
flareT.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
flareT.triangles=new[]{0,2,1,0,3,2};
var glowT=T("NukeAssets").GetField("Glow",SF);
void Charge(){
 if(fr<LaunchFrame||fr>=Ignition+5)return;
 float u=Ease((fr-LaunchFrame)/(float)(Ignition-LaunchFrame))*Mathf.Clamp01((Ignition+5-fr)/5f);
 var mat=(Material)glowT.GetValue(null);
 if(mat==null)return;
 var col=new Color(0.48f,0.8f,1f,u);
 flareT.colors=new[]{col,col,col,col};
 Vector3 nose=mzT.position+Dir()*0.65f;
 Graphics.DrawMesh(flareT,Matrix4x4.TRS(nose,fcT.mainCamera.transform.rotation,Vector3.one*(1f+u*5f)),mat,0,fcT.mainCamera,0,null,false,false);
}
var getRecord=T("NukeWorldDamage").GetMethod("TryGet",SF);
var recordArgs=new object[]{mun.bodyName,null};
bool seeded=false;
void FlightPose(){
 Vector3 up=UpV(), c=(Vector3)v.GetWorldPos3D(), m=mzT.position, d=Dir();
 if(fr<ShoulderCut){
  Vector3 sd=SunDir(), tangent=Vector3.Cross(up,sd).normalized;
  Vector3 pos=c+(sd+tangent*L(-0.32f,0.06f)).normalized*L(EstablishFar,EstablishNear)+up*L(10f,12f);
  LocalPose(pos,Quaternion.LookRotation(c-pos+up*2f,up),55f);
 }else if(fr<BeamCut){
  Vector3 side=Vector3.Cross(up,d).normalized;
  Vector3 pos=m-d*L(ShoulderBack,42f)+up*L(12f,10f)+side*L(17f,15f);
  LocalPose(pos,Quaternion.LookRotation(m+d*180f-pos,up),56f);
 }else if(fr<ReturnCut){
  if(!seeded&&(bool)getRecord.Invoke(null,recordArgs)){
   var record=recordArgs[1];
   record.GetType().GetField("seed").SetValue(record,BreakupSeed);
   seeded=true;
   Log("TRAILER hit f"+fr+" seed="+BreakupSeed);
  }
  // C. A translating eye offset toward the day side. Screen right is
  // sunward so the beam still runs from bottom left toward the Mun.
  Vector3 side=Vector3.ProjectOnPlane(SunDir(),d).normalized;
  if(side.sqrMagnitude<0.5f)side=Vector3.Cross(up,d).normalized;
  Vector3 north=Vector3.Cross(d,side).normalized;
  Vector3 focus=seeded?Focus():SC();
  float range=(SC()-(Vector3)ScaledSpace.LocalToScaledSpace((Vector3d)m)).magnitude/R-1f;
  float left=seeded?0f:range*Mathf.Clamp01((Contact-fr)/(float)(Contact-Ignition));
  float cruise=Ease(left/16f);
  // At cruise the eye travels at beam speed. Ease the last radius
  // to rest without pitching the head back out of the left edge.
  float back=ArrivalBack+left*(1f-Mathf.Exp(-left/1.2f))+2f*cruise;
  float lateral=ArrivalSide+0.64f*cruise-0.38f*(1f-cruise)*Ease(left/4f);
  float pull=Mathf.Lerp(1f,BurstPullback,Ease((fr-Break)/(float)(ReturnCut-Break)));
  Vector3 offset=-d*back+(side+north*0.20f)*lateral;
  Vector3 pos=focus+offset*(R*pull);
  Vector3 look=focus-pos-side*(offset.magnitude*R*0.12f*Ease(left/7f));
  FarPose(pos,Quaternion.LookRotation(look,north),ArrivalFov);
 }else if(fr<WideCut){
  // D. Let the previous angle clear before recording. Frame a foreground
  // station and the drifting centre with a long lens. Compensate the dolly
  // for the widening lens. Crop the outer arms and keep the hub at left.
  Vector3 aim=(Focus()-ScaledSpace.LocalToScaledSpace((Vector3d)c)).normalized;
  Vector3 side=Vector3.Cross(up,aim).normalized;
  float fov=L(ReturnFov,EndFov);
  float back=ReturnBack*Mathf.Tan(ReturnFov*0.5f*Mathf.Deg2Rad)/Mathf.Tan(fov*0.5f*Mathf.Deg2Rad);
  Vector3 pos=c-aim*back+side*ReturnSide+up*3.2f;
  Vector3 look=aim-side*(ReturnAim*Mathf.Tan(fov*0.5f*Mathf.Deg2Rad));
  LocalPose(pos,Quaternion.LookRotation(look,up),fov);
 }else{
  // E. Keep the Sun behind the camera. Frame the full projected ellipse,
  // including its nearer, larger arc. Stop the dolly for the final hold.
  Vector3 centre=ScaledSpace.LocalToScaledSpace(kerb.position);
  double ut=Planetarium.GetUniversalTime();
  Vector3 rel=(Vector3)mun.orbit.getRelativePositionAtUT(ut).xzy;
  Vector3 n=Vector3.Cross(rel,(Vector3)mun.orbit.getOrbitalVelocityAtUT(ut).xzy).normalized;
  n=Quaternion.FromToRotation(rel,(Vector3)(mun.position-kerb.position))*n;
  if(Vector3.Dot(n,Vector3.up)<0f)n=-n;
  Vector3 radial=Quaternion.AngleAxis(WideYaw,n)*Vector3.ProjectOnPlane(SunDir(),n).normalized;
  float pitch=WidePitch*Mathf.Deg2Rad;
  float distance=Mathf.Lerp(WideDistance+0.36f,WideDistance,Ease((fr-WideCut)/(float)(Hold-WideCut)));
  Vector3 pos=centre+(radial*Mathf.Cos(pitch)+n*Mathf.Sin(pitch))*(distance*sma);
  FarPose(pos,Quaternion.LookRotation(centre+radial*(0.34f*sma)-pos,n),WideFov);
 }
}
cineFn=FlightPose;
try{
 yield return Seg(ShoulderCut,Charge,30);
 yield return Seg(BeamCut-ShoulderCut,Charge);
 yield return Seg(ReturnCut-BeamCut,()=>{});
 yield return Seg(WideCut-ReturnCut,()=>{},2);
 yield return Seg(End-WideCut,RingAge,2);
}finally{
 cineFn=null;
 captureAge.SetValue(null,-1d);
 for(int j=0;j<localT.Length;j++){localT[j].cullingMask=masksT[j];localT[j].fieldOfView=fovsT[j];}
 scaledT.fieldOfView=scaledFov;
 scaledT.transform.position=ScaledSpace.LocalToScaledSpace((Vector3d)fcT.mainCamera.transform.position);
 Destroy(flareT);
 Time.captureFramerate=0;
}
Log("TRAILER frames="+fr);Log("DONE");yield break;}
Log("unknown stage");
}
void hideLinesNow(){foreach(var vv in FlightGlobals.Vessels)try{vv.orbitRenderer.drawMode=OrbitRenderer.DrawMode.OFF;vv.orbitRenderer.drawIcons=OrbitRendererBase.DrawIcons.NONE;}catch{}foreach(var bb in FlightGlobals.Bodies)try{bb.orbitDriver.Renderer.drawMode=OrbitRenderer.DrawMode.OFF;}catch{}}
void OnEnable(){Camera.onPreCull+=Cull;} void OnDisable(){Camera.onPreCull-=Cull;} void Cull(Camera cam){if(FlightCamera.fetch!=null && cam==FlightCamera.fetch.mainCamera) Aim();if(PlanetariumCamera.fetch!=null&&cam==PlanetariumCamera.Camera&&MapView.MapIsEnabled)hideLinesNow();if(cineFn!=null&&ScaledCamera.Instance!=null&&cam==ScaledCamera.Instance.cam)cineFn();} void LateUpdate(){Aim();}
void Aim(){if(cineFn!=null){cineFn();return;}if(!filming||FlightCamera.fetch==null||v==null)return;foreach(var c in FindObjectsOfType<Canvas>())if(c.renderMode!=RenderMode.WorldSpace)c.enabled=false;
Vector3 pos,rot0;Vector3 up;Quaternion rot;
if(camFree){var w=(Vector3)b.GetWorldSurfacePosition(clat,clon,calt);up=(w-(Vector3)b.position).normalized;var east=Vector3.Cross(b.transform.up,up).normalized;var nrth=Vector3.Cross(up,east).normalized;pos=w+east*camE+nrth*camN+up*camU;rot=Quaternion.LookRotation(w+up*camLook-pos,up);}
else{var vp=(Vector3)v.GetWorldPos3D();up=(vp-(Vector3)b.position).normalized;pos=vp+up*camUp;rot=Quaternion.LookRotation(((Vector3)tgt+up*look)-pos,up);}
FlightCamera.fetch.transform.SetPositionAndRotation(pos,rot);FlightCamera.fetch.mainCamera.transform.SetPositionAndRotation(pos,rot);if(ScaledCamera.Instance!=null)ScaledCamera.Instance.transform.rotation=rot;}
}
