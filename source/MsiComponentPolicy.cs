namespace SlicerCleaner {
    internal static class MsiComponentPolicy {

        internal static bool LegacyPathProvesInstalled(int extendedState,bool uniqueContext,uint queryCode,int queriedState,int legacyState){
            return extendedState==-1&&uniqueContext&&queryCode==0&&(queriedState==3||queriedState==4)&&legacyState==queriedState;
        }
        internal static bool DefinitelyAbsent(int state){return state==2||state==-7;}
        internal static bool FeatureProvesAbsent(int componentState,bool uniqueContext,int[] featureStates){
            if(DefinitelyAbsent(componentState))return true;
            return componentState==-1&&uniqueContext&&featureStates!=null&&featureStates.Length>0&&System.Linq.Enumerable.All(featureStates,s=>s==1||s==2);
        }
    }
}
