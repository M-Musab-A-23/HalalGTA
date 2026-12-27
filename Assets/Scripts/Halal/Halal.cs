using UnityEngine;

/// <summary>
/// Ties the halal systems to the game: zakat and sadaqah from the wallet (Giving), the game clock, the
/// prayer reminders and the missions' record go into the save and come back from it. Reminds once a game
/// day when zakat is due; paying is always the player's choice (menu: Esc, Zakat and sadaqah).
/// </summary>
public class Halal : MonoBehaviour
{
    static Halal current;
    public static Halal Current => current ? current : current = FindFirstObjectByType<Halal>();

    public Giving giving = new();
    [Tooltip("The nisab in rupees (settings can change it).")]
    public long nisab = Giving.DefaultNisab;
    int remindedDay = -1;

    public int Today => GameClock.Current ? GameClock.Current.Day : 0;

    void Awake()
    {
        current = this;
        Hook();
    }

    /// <summary>Joins the save and load (Awake does it; editor tests call it, Awake does not run there).</summary>
    public void Hook()
    {
        JobBoard.Saving -= Collect; JobBoard.Loaded -= Restore;
        JobBoard.Saving += Collect; JobBoard.Loaded += Restore;
    }

    void OnDestroy()
    {
        JobBoard.Saving -= Collect;
        JobBoard.Loaded -= Restore;
        if (current == this) current = null;
    }

    void Update()
    {
        var jobs = JobBoard.Current;
        if (!jobs || !GameClock.Current) return;
        Check(jobs, nisab, Today);
    }

    /// <summary>Moves the zakat year on and reminds when zakat falls due (public for tests).</summary>
    public void Check(JobBoard jobs, long nisab, int today)
    {
        giving.Update(jobs.Wallet, nisab, today);
        if (giving.Due(jobs.Wallet, nisab, today) && remindedDay != today)
        {
            remindedDay = today;
            Prayers.Current?.Say($"Zakat is due: {Fare.Rs(Giving.Zakat(jobs.Wallet, nisab))} (2.5 % of your savings, a full year above the nisab). Esc: Zakat and sadaqah.", 10f);
        }
    }

    public long PayZakat()
    {
        var jobs = JobBoard.Current;
        if (!jobs) return 0;
        long wallet = jobs.Wallet;
        long paid = giving.PayZakat(ref wallet, nisab, Today);
        jobs.Wallet = wallet;
        if (paid > 0) jobs.SaveGame();
        return paid;
    }

    public bool GiveSadaqah(long amount)
    {
        var jobs = JobBoard.Current;
        if (!jobs) return false;
        long wallet = jobs.Wallet;
        if (!giving.GiveSadaqah(ref wallet, amount)) return false;
        jobs.Wallet = wallet;
        jobs.SaveGame();
        return true;
    }

    public void ResetProgress()
    {
        giving = new Giving();
        remindedDay = -1;
        var clock = GameClock.Current;
        if (clock) clock.NewGame(System.DateTime.Now.Date);
        Prayers.Current?.Restore(null, 0, 0);
        Reset?.Invoke();
    }

    /// <summary>A new game: other parts clear their record.</summary>
    public static event System.Action Reset;

    // ------------------------------------------------------------------ save
    void Collect(SaveData d)
    {
        d.giving = giving;
        var clock = GameClock.Current;
        if (clock) { d.clockDay = clock.Day; d.clockMinute = clock.Minute; }
        var p = Prayers.Current;
        if (p) { d.prayed = p.prayed; d.prayedAtMasjid = p.prayedAtMasjid; d.prayersDone = p.DoneList(clock ? clock.Day : 0); }
    }

    void Restore(SaveData d)
    {
        giving = d.giving ?? new Giving();
        remindedDay = -1;
        var clock = GameClock.Current;
        if (clock) { if (d.clockDay > 0) clock.Set(d.clockDay, d.clockMinute); else clock.NewGame(System.DateTime.Now.Date); }
        Prayers.Current?.Restore(d.prayersDone, d.prayed, d.prayedAtMasjid);
    }
}
