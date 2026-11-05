using System;
using System.IO;
using System.Security;
using System.Xml;
namespace SlicerCleaner {
    internal static class DeferredTaskPolicy {

        internal const int CreationFlags=18;
        internal static bool IsMissingTask(Exception error){return (error is FileNotFoundException||error is System.Runtime.InteropServices.COMException)&&(uint)error.HResult==0x80070002u;}
        internal static void AssertMatches(string xml,string sid,string folder,string id,Func<string,string> resolveUser=null){
            Guid value;if(!Guid.TryParseExact(id,"N",out value)||String.IsNullOrWhiteSpace(sid)||String.IsNullOrEmpty(xml)||xml.Length>131072)throw new IOException("Invalid scheduled continuation identity.");
            XmlDocument doc=new XmlDocument{XmlResolver=null};using(StringReader input=new StringReader(xml))using(XmlReader reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=131072}))doc.Load(reader);
            XmlNamespaceManager ns=new XmlNamespaceManager(doc.NameTable);ns.AddNamespace("t","http://schemas.microsoft.com/windows/2004/02/mit/task");
            Func<string,string> text=delegate(string path){XmlNodeList nodes=doc.SelectNodes(path,ns);if(nodes.Count!=1)throw new IOException("Ambiguous scheduled task fields.");return nodes[0].InnerText;};
            Func<string,bool> sameUser=delegate(string account){return account==sid||resolveUser!=null&&resolveUser(account)==sid;};

            XmlNodeList enabled=doc.SelectNodes("/t:Task/t:Triggers/t:LogonTrigger/t:Enabled",ns);
            if(enabled.Count>1||enabled.Count==1&&enabled[0].InnerText!="true")throw new IOException("Scheduled logon trigger is disabled or ambiguous.");
            if(doc.SelectNodes("/t:Task/t:Actions/*",ns).Count!=1||doc.SelectNodes("/t:Task/t:Triggers/*",ns).Count!=1||doc.SelectNodes("/t:Task/t:Principals/*",ns).Count!=1||doc.SelectNodes("//t:Repetition",ns).Count!=0||text("/t:Task/t:Actions/@Context")!="Owner"||text("/t:Task/t:Principals/t:Principal/@id")!="Owner")throw new IOException("Scheduled task structure changed.");
            if(!PathRules.Same(text("/t:Task/t:Actions/t:Exec/t:Command"),Path.Combine(folder,"SlicerCleaner.exe"))||text("/t:Task/t:Actions/t:Exec/t:Arguments")!="--resume-cleanup "+id||!PathRules.Same(text("/t:Task/t:Actions/t:Exec/t:WorkingDirectory"),folder)||!sameUser(text("/t:Task/t:Principals/t:Principal/t:UserId"))||text("/t:Task/t:Principals/t:Principal/t:LogonType")!="InteractiveToken"||text("/t:Task/t:Principals/t:Principal/t:RunLevel")!="HighestAvailable"||!sameUser(text("/t:Task/t:Triggers/t:LogonTrigger/t:UserId"))||text("/t:Task/t:Triggers/t:LogonTrigger/t:Delay")!="PT30S")throw new IOException("Scheduled task action/user/trigger changed; not removed automatically.");
        }
        private static string Escape(string s){return SecurityElement.Escape(s);}
        internal static string Xml(string sid,string folder,string id){return "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>One-shot user-approved Slicer Cleaner continuation after a Windows restart.</Description></RegistrationInfo><Triggers><LogonTrigger><Enabled>true</Enabled><UserId>"+Escape(sid)+"</UserId><Delay>PT30S</Delay></LogonTrigger></Triggers><Principals><Principal id=\"Owner\"><UserId>"+Escape(sid)+"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>false</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled></Settings><Actions Context=\"Owner\"><Exec><Command>"+Escape(Path.Combine(folder,"SlicerCleaner.exe"))+"</Command><Arguments>--resume-cleanup "+id+"</Arguments><WorkingDirectory>"+Escape(folder)+"</WorkingDirectory></Exec></Actions></Task>";}
    }
}
