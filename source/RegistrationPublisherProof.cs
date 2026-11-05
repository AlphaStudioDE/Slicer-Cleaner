using System;
using System.IO;
using System.Linq;
using System.Threading;
namespace SlicerCleaner {
    internal static class RegistrationPublisherProof {
        internal static bool Accepts(Product product,Registration registration,string path,string[] applications,ExecutionScope scope){
            EvidenceFile proof;return Accepts(product,registration,path,applications,scope,CancellationToken.None,out proof);
        }
        internal static bool Accepts(Product product,Registration registration,string path,string[] applications,ExecutionScope scope,CancellationToken token,out EvidenceFile proof){
            proof=null;
            if(ProductIdentity.PublisherMatches(product,registration.Publisher))return true;
            bool missing=product.AllowMissingRegistrationPublisher&&String.IsNullOrWhiteSpace(registration.Publisher);
            bool placeholder=(product.RegistrationPublisherExceptions??new string[0]).Contains((registration.Publisher??"").Trim(),StringComparer.OrdinalIgnoreCase);
            if((!missing&&!placeholder)||registration.ManagedPackage||registration.Product!=product||!product.Matches(registration.DisplayName)||applications==null||scope==null)return false;
            string icon=Discovery.InstallFromIcon(product,registration.DisplayIcon),uninstall=Discovery.InstallFromUninstall(product,registration.OriginalUninstall);
            if(missing&&(product.RegistrationExecutableHashes??new string[0]).Length>0){
                if(uninstall==null||!PathRules.Same(uninstall,path)||!String.IsNullOrWhiteSpace(registration.DisplayIcon)&&(icon==null||!PathRules.Same(icon,path)))return false;
                proof=KnownUnregisteredApplications.Witness(product,path,scope,token,product.RegistrationExecutableHashes);
                if(proof==null||!applications.Contains(proof.Path,StringComparer.OrdinalIgnoreCase)){proof=null;return false;}return true;
            }
            if(!product.RequireMetadataProof)return false;
            if(icon==null||uninstall==null||!PathRules.Same(icon,path)||!PathRules.Same(uninstall,path))return false;

            return applications.Any(file=>PathRules.Within(file,path)&&product.Executables.Contains(Path.GetFileName(file),StringComparer.OrdinalIgnoreCase)&&
                scope.Storage.Exists(file,false)&&ProductIdentity.Matches(product,scope.Storage.ReadExecutableIdentity(file)));
        }
    }
}
