using System.Linq;
using System.Web.Script.Serialization;
namespace SlicerCleaner {
 internal static class AuthorizationBindings {
  internal static string Json(object value){return new JavaScriptSerializer().Serialize(value);}
  internal static object Stamp(FileStamp s){return s==null?null:new object[]{s.Volume,s.IndexHigh,s.IndexLow,s.CreatedHigh,s.CreatedLow,s.WriteHigh,s.WriteLow,s.Length,s.Links,s.Directory,s.Hash};}
  private static object Data(DataLocation d){return d==null?null:new object[]{d.Base,d.Relative,d.Evidence,d.Source,d.Areas,d.Files,d.Conflicts};}
  private static object Automatic(AutomaticRule a){return a==null?null:new object[]{a.Namespaces,a.VendorContainers,a.IdentityKeys,a.MarkerFiles,a.RegistryKeys,a.Bases,a.ProfileNamespaces,a.VersionChildren,a.InstallIniFiles,a.Reference,a.Evidence};}
  private static object ProductValue(Product p){return p==null?null:new object[]{p.Id,p.Name,p.Category,p.Aliases,p.Family,p.Executables,p.Data==null?null:p.Data.Select(Data).ToArray(),p.Publishers,p.Source,p.Coverage,p.Notes,Automatic(p.Automatic),p.RequireMetadataProof,p.FolderAliases,p.AllowMissingRegistrationPublisher,p.UninstallIconNames,p.UnregisteredExecutableHashes,p.RegistrationExecutableHashes,p.RegistrationPublisherExceptions};}
  internal static string Root(RootTarget r){return Json(new object[]{ProductValue(r.Product),PathRules.Normalize(r.Path),(int)r.Kind,r.SingleFile,r.UserConfirmedData,r.VerifiedApplications,Data(r.DataRule),r.AutomaticProof.Select(e=>new object[]{e.Path,Stamp(e.Stamp),e.Executable}).ToArray(),r.Complete,Stamp(r.Identity),r.ShortcutProofHash,r.Package==null?null:r.Package.Binding()});}
  internal static string Item(int root,PlanItem item){return Json(new object[]{root,PathRules.Normalize(item.Path),item.IsDirectory,Stamp(item.Stamp)});}
  internal static string Packages(System.Collections.Generic.IEnumerable<ManagedPackage> packages){return Json(packages.Select(p=>p.Binding()).ToArray());}
 }
}
