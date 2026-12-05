using Microsoft.EntityFrameworkCore;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;

namespace SmartBusinessHub.Api.Services;

/// <summary>Double-entry posting. Every entry must balance; entries are never edited, only reversed.</summary>
public class LedgerService(AppDbContext db, NumberingService numbers, ICurrentUser user)
{
    private readonly Dictionary<string, Account> _roleCache = new();

    public async Task<Account> ByRoleAsync(string role)
    {
        if (_roleCache.TryGetValue(role, out var a)) return a;
        a = await db.Accounts.FirstOrDefaultAsync(x => x.SystemRole == role)
            ?? throw new BusinessException($"System account '{role}' is missing from the chart of accounts.");
        _roleCache[role] = a;
        return a;
    }

    public async Task<Account> CashOrBankAsync(long accountId)
    {
        var a = await db.Accounts.FindAsync(accountId) ?? throw new BusinessException("Payment account not found.");
        if (!a.IsCashOrBank || !a.Active) throw new BusinessException("The selected account is not an active cash or bank account.");
        return a;
    }

    public class EntryBuilder
    {
        public List<JournalLine> Lines { get; } = new();
        public EntryBuilder Dr(Account a, decimal amount, long? customerId = null, long? supplierId = null, string? memo = null)
            => Add(a, amount, 0, customerId, supplierId, memo);
        public EntryBuilder Cr(Account a, decimal amount, long? customerId = null, long? supplierId = null, string? memo = null)
            => Add(a, 0, amount, customerId, supplierId, memo);

        private EntryBuilder Add(Account a, decimal dr, decimal cr, long? c, long? s, string? memo)
        {
            dr = Money.R2(dr); cr = Money.R2(cr);
            if (dr == 0 && cr == 0) return this;
            // Normalise negative amounts onto the opposite side.
            if (dr < 0) { cr = -dr; dr = 0; }
            if (cr < 0) { dr = -cr; cr = 0; }
            Lines.Add(new JournalLine { AccountId = a.Id, Debit = dr, Credit = cr, CustomerId = c, SupplierId = s, Memo = memo });
            return this;
        }
    }

    public async Task<JournalEntry> PostAsync(DateOnly date, string description, string sourceType, long? sourceId, long? branchId, EntryBuilder b)
    {
        var dr = b.Lines.Sum(l => l.Debit);
        var cr = b.Lines.Sum(l => l.Credit);
        if (b.Lines.Count < 2) throw new BusinessException("A journal entry needs at least two lines.");
        if (dr != cr) throw new BusinessException($"Journal entry is not balanced (debit {dr:0.00} / credit {cr:0.00}).");
        var e = new JournalEntry
        {
            Number = await numbers.NextAsync("journal"), Date = date, Description = description, SourceType = sourceType,
            SourceId = sourceId, BranchId = branchId, UserId = user.UserId, Lines = b.Lines,
        };
        db.JournalEntries.Add(e);
        await db.SaveChangesAsync();
        return e;
    }

    public async Task<JournalEntry> ReverseAsync(long entryId, DateOnly date, string reason)
    {
        var e = await db.JournalEntries.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == entryId) ?? throw new NotFoundException();
        if (e.Reversed) throw new BusinessException("This entry has already been reversed.");
        if (e.SourceType != "manual") throw new BusinessException("Automatic entries are reversed through their source document (return, refund or cancellation).");
        var b = new EntryBuilder();
        foreach (var l in e.Lines)
            b.Lines.Add(new JournalLine { AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, CustomerId = l.CustomerId, SupplierId = l.SupplierId, Memo = l.Memo });
        e.Reversed = true;
        var r = await PostAsync(date, $"Reversal of {e.Number}: {reason}", "manual", null, e.BranchId, b);
        r.ReversesEntryId = e.Id;
        await db.SaveChangesAsync();
        return r;
    }

    /// <summary>Balance (debit - credit) of an account up to and including a date.</summary>
    public async Task<decimal> BalanceAsync(long accountId, DateOnly? upTo = null, long? customerId = null, long? supplierId = null)
    {
        var q = db.JournalLines.Where(l => l.AccountId == accountId);
        if (upTo is { } d) q = q.Where(l => l.JournalEntry!.Date <= d);
        if (customerId is { } c) q = q.Where(l => l.CustomerId == c);
        if (supplierId is { } s) q = q.Where(l => l.SupplierId == s);
        return await q.SumAsync(l => (decimal?)(l.Debit - l.Credit)) ?? 0;
    }

    public async Task<decimal> CustomerBalanceAsync(long customerId) =>
        await BalanceAsync((await ByRoleAsync(AccountRoles.Receivable)).Id, customerId: customerId);

    /// <summary>Positive = we owe the supplier.</summary>
    public async Task<decimal> SupplierBalanceAsync(long supplierId) =>
        -await BalanceAsync((await ByRoleAsync(AccountRoles.Payable)).Id, supplierId: supplierId);
}
