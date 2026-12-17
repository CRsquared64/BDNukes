using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections;using UnityEngine;
[KSPAddon(KSPAddon.Startup.MainMenu,true)]
public class ClaudeTest:MonoBehaviour {
 string dir;void Awake(){dir=KSPUtil.ApplicationRootPath+"ClaudeTest/";Directory.CreateDirectory(dir);DontDestroyOnLoad(gameObject);Application.runInBackground=true;StartCoroutine(Load());}
 IEnumerator Load(){yield return new WaitForSecondsRealtime(3);HighLogic.SaveFolder="Claude-Test";var g=GamePersistence.LoadGame("persistent",HighLogic.SaveFolder,true,false);HighLogic.CurrentGame=g;g.startScene=GameScenes.FLIGHT;FlightDriver.StartAndFocusVessel(g,0);}
 void Update(){if(HighLogic.LoadedScene!=GameScenes.SPACECENTER && (!HighLogic.LoadedSceneIsFlight||!FlightGlobals.ready||FlightGlobals.ActiveVessel==null))return;
 var file=dir+"run.txt";if(!File.Exists(file))return;File.Delete(file);try{Assembly.Load(File.ReadAllBytes(dir+"probe.dll")).GetType("Probe").GetMethod("Run").Invoke(null,null);}catch(Exception e){Debug.LogException(e);}}
}
