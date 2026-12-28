using System;

/// <summary>
/// Zakat and sadaqah. Zakat is 2.5 % of all the player's savings once they have stayed at or above the
/// nisab for a full lunar year (354 days of game time, the hawl). The year starts on the day the savings
/// first reach the nisab. When it ends: savings still at or above the nisab -> zakat is due; below it ->
/// nothing is due and a new year starts when the nisab is reached again. Zakat may be paid early, during
/// the year; it then counts for that year. Sadaqah is any gift, at any time. Nothing is ever taken
/// without the player choosing to pay, and there is no penalty for not paying: the game only reminds.
/// </summary>
[Serializable]
public class Giving
{
    public const double Rate = 0.025;
    public const int HawlDays = 354;
    /// <summary>
    /// The default nisab, in rupees: the official figure for zakat deduction in 2026 (State Bank of Pakistan,
    /// BPRD Circular Letter 3 of 2026). The value of 612.36 g of silver changes; settings can set it.
    /// </summary>
    public const long DefaultNisab = 503529;
    /// <summary>The default before settings version 2.</summary>
    public const long OldDefaultNisab = 150000;

    /// <summary>Game day the current zakat year began, or -1 while the savings have not reached the nisab.</summary>
    public int hawlStart = -1;
    /// <summary>The year (by its start day) for which zakat was paid early, or -1.</summary>
    public int paidFor = -1;
    public long zakatPaid, sadaqahGiven;
    public int zakatTimes, sadaqahTimes;

    /// <summary>Zakat on these savings: 2.5 % of all of it, rounded up to the rupee, or nothing below the nisab.</summary>
    public static long Zakat(long savings, long nisab) => savings >= nisab && savings > 0 ? (long)Math.Ceiling(savings * Rate - 1e-9) : 0L;

    /// <summary>Moves the zakat year on to the given day: starts it, ends it, or rolls it over.</summary>
    public void Update(long savings, long nisab, int today)
    {
        if (hawlStart < 0)
        {
            if (savings >= nisab) { hawlStart = today; paidFor = -1; }
            return;
        }
        // a year that ended without zakat being due (below the nisab) or already paid early rolls on
        while (hawlStart >= 0 && today >= hawlStart + HawlDays && (paidFor == hawlStart || savings < nisab))
        {
            if (paidFor == hawlStart) { hawlStart += HawlDays; paidFor = -1; if (savings < nisab) hawlStart = -1; }
            else { hawlStart = -1; paidFor = -1; }
        }
        if (hawlStart < 0 && savings >= nisab) hawlStart = today;
    }

    /// <summary>Zakat is due now: a full year above the nisab, and not paid for it.</summary>
    public bool Due(long savings, long nisab, int today) =>
        hawlStart >= 0 && today >= hawlStart + HawlDays && paidFor != hawlStart && savings >= nisab;

    /// <summary>Days left in the current zakat year (0 when due), or -1 when no year is running.</summary>
    public int DaysLeft(int today) => hawlStart < 0 ? -1 : Math.Max(0, hawlStart + HawlDays - today);

    /// <summary>Zakat for the current year is already settled (paid early).</summary>
    public bool PaidThisYear => hawlStart >= 0 && paidFor == hawlStart;

    /// <summary>
    /// Pays zakat on the given savings: when due, or early for the year under way. Returns the amount
    /// (0 when nothing can be paid: below the nisab, or this year is paid).
    /// </summary>
    public long PayZakat(ref long savings, long nisab, int today)
    {
        Update(savings, nisab, today);
        long amount = Zakat(savings, nisab);
        if (amount <= 0 || hawlStart < 0 || PaidThisYear) return 0L;
        bool due = Due(savings, nisab, today);
        savings -= amount;
        zakatPaid += amount;
        zakatTimes++;
        if (due) { hawlStart += HawlDays; paidFor = -1; }        // the next year began on the anniversary
        else paidFor = hawlStart;                                // paid early: this year is settled
        return amount;
    }

    /// <summary>Gives sadaqah from the savings. False when the amount is not positive or more than there is.</summary>
    public bool GiveSadaqah(ref long savings, long amount)
    {
        if (amount <= 0 || amount > savings) return false;
        savings -= amount;
        sadaqahGiven += amount;
        sadaqahTimes++;
        return true;
    }
}
