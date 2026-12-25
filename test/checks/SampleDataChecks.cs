using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Windows.Security.Credentials.UI;

namespace Entryleaf;
public partial class Shell
{
    async Task<int> VerifySampleData(string phase)
    {
        string dir = LoginPreviewDirectory("sessions");
        string log = Path.Combine(dir,"data-"+phase+".txt");
        File.WriteAllText(log,"");
        string step = "initial";
        static async Task ExpectRejection(Func<Task<DemoStorage.State>> operation)
        {
            try { await operation(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException();
        }
        void Check(bool condition,string message)
        {
            step=message;
            if (!condition) throw new InvalidOperationException();
            File.AppendAllText(log,message+" PASS\n");
        }
        try
        {
            Check(!allowWindowsPrompt && !IsLoaded && locked && !preferenceError && prefs!=null,
                "separate non-interactive sample store");
            var wanted = new Preferences(Appearance:2,ReviewSource:3,IdleMinutes:1,MinimizeLock:true,
                StarsFirst:false,PreferHello:true,DirectorySort:1,OpenDirectory:false);
            if (phase=="create")
            {
                Check(!storage.Exists && settings == new Preferences(),"safe defaults and no previous storage");
                var available = await CheckWindowsVerifier();
                File.AppendAllText(log,"Windows verification availability only: "+(available?.ToString() ?? "Unavailable")+"\n");
                foreach(var value in Enum.GetValues<UserConsentVerificationResult>())
                    Check(AcceptConsent(value,3,3,true,true)==(value==UserConsentVerificationResult.Verified),
                        "verification decision "+value);
                Check(!AcceptConsent(UserConsentVerificationResult.Verified,1,2,true,true) &&
                    !AcceptConsent(UserConsentVerificationResult.Verified,1,1,false,true) &&
                    !AcceptConsent(UserConsentVerificationResult.Verified,1,1,true,false),
                    "stale or non-foreground result refused");
                Check(AcceptConsent(UserConsentVerificationResult.Verified,1,1,true,true,59999) &&
                    !AcceptConsent(UserConsentVerificationResult.Verified,1,1,true,true,60000),
                    "verified consent expires at the sixty second boundary");
                SavePreference(wanted);
                Check(!preferenceError && prefs!.Read()==wanted,"preferences written and read");
                SavePreference(wanted with {IdleMinutes=0,ReviewSource=5});
                Check(prefs!.Read()==wanted,"invalid settings not stored");
                SavePreference(wanted with { DirectorySort=4 });
                Check(prefs!.Read()==wanted,"out of range sort rejected");
                var catalog=Enumerable.Range(0,60).Select(DemoStorage.Sample).ToArray();
                Check(catalog.GroupBy(x=>(x.Origin,Label:DemoSites.Mask(x))).All(group=>
                    group.Select(x=>x.Username).Distinct().Count()==1) &&
                    catalog.All(x=>!DemoSites.Mask(x).Contains(x.Username)),
                    "masked names distinguish every identity at each site across 60 allowed variants");
                var first = await storage.Run("create",0);
                var plan = SamplePlan(wanted.ReviewSource,first.Rows());
                Check(plan.Added.Length==6 && plan.Review.ThenEdge && plan.Review.Changed==0 &&
                    storage.Current(first),"Chrome plan leaves empty revision unchanged");
                var six=await storage.Run("save",0,first,DemoStorage.Encode(plan.Added));
                Check(six.Rows().Length==6 && storage.Current(six),"six Chrome rows verified");
                var marked=await storage.Run("pin",0,six,1L<<5);
                Check(marked.Pins==(1L<<5) && marked.Mask==six.Mask && !storage.Current(six),"star changes revision only");
                await ExpectRejection(()=>storage.Run("pin",0,marked,1L<<14));
                await ExpectRejection(()=>storage.Run("pin",0,marked,3));
                await ExpectRejection(()=>storage.Run("pin",0,six,1L<<5));
                Check(storage.Current(marked),"nonmember multi-star and stale requests leave original unchanged");
                Check(await storage.Run("backup",0,marked)==marked && storage.HasBackup,"verified six-row backup");
            }
            else
            {
                Check(settings==wanted && sort==1 && Theme.SelectedIndex==2 && !prioritizeFavorites && !HasReview,
                    "restart reloads non-secret preferences, no background review");
                var prior = await storage.Run("open",0);
                if (phase=="open")
                {
                    Check(prior.Pins==(1L<<5),"restart reads star before merge");
                    var chrome = SamplePlan(3,prior.Rows());
                    Check(chrome.Added.Length==0 && chrome.Review.Changed==0 && chrome.Review.ThenEdge,
                        "unchanged Chrome can skip to Edge");
                    var edge = SamplePlan(2,prior.Rows());
                    Check(edge.Added.Length==3 && edge.Review is {Skipped:3,Changed:1,ThenEdge:false},
                        "three new two identical one changed");
                    var row = edge.Review.Items.Single(x=>x.Changed);
                    long preserved = MergeMask(prior.Rows(),edge.Added,edge.Review);
                    Check((preserved & (1L<<5))!=0 && (preserved & (1L<<14))==0 && storage.Current(prior),
                        "keep existing is default without writing");
                    row.UseIncoming=true;
                    long selectedMask=MergeMask(prior.Rows(),edge.Added,edge.Review);
                    var merged=await storage.Run("merge",0,prior,selectedMask);
                    Check(merged.Rows().Length==9 && merged.Rows().Contains(DemoStorage.Sample(14)) &&
                        !merged.Rows().Contains(DemoStorage.Sample(5)) && storage.Current(merged),
                        "one conflict replaced and nine verified");
                    Check(merged.Pins==(1L<<14),"merge transfers star by exact origin and username");
                    var backup=await storage.Run("inspect",0,merged);
                    Check(backup==prior && storage.Current(merged) && BackupDelta(merged,backup)==(0,3,1,0),
                        "backup comparison counts additions removals password changes and stars without writing");
                    await ExpectRejection(()=>storage.Run("restore",0,merged,expectedBackup:merged));
                    await ExpectRejection(()=>storage.Run("backup",0,merged,expectedBackup:merged));
                    Check(storage.Current(merged) && storage.Current(backup,true),"unreviewed backup revisions rejected");
                    ApplySnapshot(merged,"open",0);
                    managing=true;
                    SyncControls();
                    RenderSnapshotChecks(merged,backup,dir);
                    Check(storage.Current(merged) && storage.Current(backup,true),
                        "detached views at 1060 and 420 DIP preserve both files and fit masked suffixes down to 392 DIP");
                    Check(favorites.Count==1 && directory.Length==9 &&
                        ResultRows.Items.Cast<DirectoryRow>().First().Sample==14,"directory applies saved stars-first sort");
                    Search.Text="  ATLAS   Lun ";
                    Check(filtered.SequenceEqual([DemoStorage.Sample(8)]),"multi-word search matches across fields");
                    Remember("atlas.example","demo-luna");
                    Remember("garden.example","demo-luna");
                    Remember("atlas.example","demo-luna");
                    FilterDirectory(false,true);
                    Search.Clear();
                    Check(filtered.SequenceEqual([DemoStorage.Sample(8),DemoStorage.Sample(14)]),
                        "recents preserve most-recent-first order for distinct sites and suppress repeats");
                    FilterDirectory(false);
                    Search.Text="lun";
                    Check(filtered.Length==3 && AllTabCount.Text=="9" && FavTabCount.Text=="1",
                        "filtered search keeps navigation totals");
                    FilterDirectory(true);
                    Check(filtered.Length==1 && filtered.Single()==DemoStorage.Sample(14),"favorite filter on matched subset");
                    long now=lastInteraction;
                    Check(!CheckIdle(now+59999) && CheckIdle(now+60000) && locked && accounts.Length==0,
                        "simulated idle expiry clears memory");
                }
                else
                {
                    var chrome=SamplePlan(3,prior.Rows());
                    var edge=SamplePlan(2,prior.Rows());
                    Check(prior.Rows().Length==9 && chrome.Review.Changed==1 && chrome.Added.Length==0 &&
                        edge.Added.Length==0 && edge.Review.Changed==0 && storage.Current(prior),
                        "second restart verifies exact conflict outcome");
                    Check(prior.Pins==(1L<<14),"replacement star survives another restart");
                    var renamed=await storage.Run("edit",0,prior,(prior.Mask & ~(1L<<14)) | (1L<<59));
                    Check(renamed.Pins==(1L<<59),"star follows edited alias and password");
                    var deleted=await storage.Run("delete",0,renamed,renamed.Mask & ~(1L<<59));
                    Check(deleted.Pins==0,"deletion removes the star");
                    var readded=await storage.Run("save",0,deleted,prior.Mask);
                    Check(readded.Pins==0 && BackupDelta(prior,readded)==(0,0,0,1),"re-added account gets no stale star");
                    var backup=await storage.Run("inspect",0,readded);
                    var restored=await storage.Run("restore",0,readded,expectedBackup:backup);
                    Check(restored==backup && restored.Pins==(1L<<5) && await storage.Run("open",0)==backup,
                        "verified restore and reopen return exact starred revision");
                    var unpinned=await storage.Run("pin",0,restored,1L<<5);
                    Check(unpinned.Pins==0 && storage.Current(unpinned),"last star removed");
                    restored=await storage.Run("restore",0,unpinned,expectedBackup:backup);
                    Check(restored.Rows().Length==6 && SamplePlan(1,restored.Rows()).Review.Changed==0 &&
                        storage.Current(restored),"restore exact Chrome baseline");
                    SavePreference(settings with { ReviewSource=0 });
                    Check(prefs!.Read().ReviewSource==0,"opt out saved");
                }
            }
            Check(locked && accounts.Length==0 && !IsLoaded,"no live login or unlocked UI");
            return 0;
        }
        catch (Exception error)
        {
            File.AppendAllText(log,step+" FAIL "+error.GetType().Name+
                (error is InvalidOperationException && error.Message.StartsWith("SNAPSHOT_",StringComparison.Ordinal)
                  ? " "+error.Message : "")+"\n");
            return 1;
        }
    }
}
