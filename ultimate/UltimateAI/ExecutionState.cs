using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace cAlgo.Robots.UltimateAI
{
    // Broker-independent state. The adapter must save it before submitting an order,
    // and after every transition. A pending write must never authorize a send.
    public sealed class ExecutionState
    {
        public int Version { get; set; } = 1;
        public string AccountIdentity { get; set; } = "";
        public double OriginBalance { get; set; }
        public double RealizedPeak { get; set; }
        public DateTime LastReconciledUtc { get; set; } = DateTime.MinValue;
        public Dictionary<string, string> ClosedFingerprints { get; set; } = new Dictionary<string, string>();
        public List<OrderIntent> Intents { get; set; } = new List<OrderIntent>();
        public List<SymbolBackoff> Backoffs { get; set; } = new List<SymbolBackoff>();
        public List<PendingClose> PendingCloses { get; set; } = new List<PendingClose>();
        public Dictionary<string, long> ObservedReceipts { get; set; } = new Dictionary<string, long>();
        public string IntegrityFault { get; set; } = "";
        // Added in V5. Old persisted state deserializes with an empty proof catalog.
        public Dictionary<long, PositionVolumeProof> ObservedPositionVolumes { get; set; } = new Dictionary<long, PositionVolumeProof>();
        // Null on legacy snapshots; no proof is inferred during migration.
        public List<long> LastReconciledOpenIds { get; set; }
    }

    public sealed class PendingClose
    {
        public long PositionId { get; set; }
        public long ExpectedDealId { get; set; }
        public List<string> PreviouslyKnownDealIds { get; set; } = new List<string>();
    }

    public sealed class PositionVolumeProof
    {
        public long PositionId { get; set; }
        public string Symbol { get; set; } = "";
        public DateTime EntryUtc { get; set; }
        public double TotalUnits { get; set; }
    }

    public readonly struct ClosedDeal
    {
        public readonly long DealId, PositionId;
        public readonly string Symbol;
        public readonly DateTime EntryUtc, CloseUtc;
        public readonly double Net, Units;
        public ClosedDeal(long dealId, long positionId, string symbol, DateTime entryUtc, DateTime closeUtc, double net, double units)
        { DealId = dealId; PositionId = positionId; Symbol = symbol; EntryUtc = entryUtc; CloseUtc = closeUtc; Net = net; Units = units; }
    }

    public readonly struct OpenExposure
    {
        public readonly long PositionId;
        public readonly string Symbol;
        public readonly DateTime EntryUtc;
        public readonly double Units;
        public OpenExposure(long positionId, string symbol, DateTime entryUtc, double units = 0)
        { PositionId = positionId; Symbol = symbol; EntryUtc = entryUtc; Units = units; }
    }

    public sealed class LedgerSnapshot
    {
        public bool Valid { get; internal set; }
        public bool Transient { get; internal set; }
        public string Reason { get; internal set; } = "UNREAD";
        public double OriginBalance, Balance, Peak, DayStart, DayNet, WeekNet;
        public int DayEntries, WeekEntries, TotalPositions;
        public int RecoveredAlreadyRecordedCloses;
        public static LedgerSnapshot Wait(string reason) => new LedgerSnapshot { Transient = true, Reason = reason };
        public static LedgerSnapshot Fault(string reason) => new LedgerSnapshot { Reason = reason };
    }

    public static class ExecutionLedger
    {
        public static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        public static bool Positive(double x) => Finite(x) && x > 0;
        public static DateTime Monday(DateTime utc) => utc.Date.AddDays(-(((int)utc.DayOfWeek + 6) % 7));
        private static bool Clock(DateTime x) => x.Kind != DateTimeKind.Local && x != DateTime.MinValue;
        private static string Fingerprint(ClosedDeal d) => string.Join("|", d.PositionId.ToString(CultureInfo.InvariantCulture),
            d.Symbol, d.EntryUtc.Ticks.ToString(CultureInfo.InvariantCulture), d.CloseUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            d.Net.ToString("R", CultureInfo.InvariantCulture), d.Units.ToString("R", CultureInfo.InvariantCulture));
        private static bool SameIdentity(string before, string after)
        {
            if (before == null || after == null) return false;
            var a = before.Split('|'); var b = after.Split('|');
            return a.Length == 6 && b.Length == 6 && Enumerable.Range(0, 6).Where(i => i != 4).All(i => a[i] == b[i]);
        }

        // Call from the broker position-closed event before removing its reserved risk.
        // If the event supplies the final deal ID, pass it. Otherwise a NEW close deal
        // for this position must become visible; an old partial close is insufficient.
        public static void ExpectClose(ExecutionState state, long positionId, long expectedClosingDealId = 0)
        {
            if (state == null || positionId <= 0 || expectedClosingDealId < 0) throw new ArgumentException("Invalid close identity");
            if (state.PendingCloses.Any(x => x.PositionId == positionId)) return;
            string prefix = positionId.ToString(CultureInfo.InvariantCulture) + "|";
            state.PendingCloses.Add(new PendingClose { PositionId = positionId, ExpectedDealId = expectedClosingDealId,
                PreviouslyKnownDealIds = state.ClosedFingerprints.Where(x => x.Value.StartsWith(prefix, StringComparison.Ordinal)).Select(x => x.Key).ToList() });
        }

        // Uses ALL account realized trades, not just this robot's label. A valid old
        // manual/bot trade is risk history, not a reason to permanently disable trading.
        // Cash operations or incomplete history cannot silently reset the origin.
        // knownOriginalBalance must describe the opening cash balance BEFORE supplied
        // realized history; it must not be the current account balance or demo target.
        public static LedgerSnapshot Reconcile(ExecutionState state, string accountIdentity, DateTime now,
            double balanceBefore, double balanceAfter, double equity,
            IEnumerable<ClosedDeal> closedDeals, IEnumerable<OpenExposure> openPositions,
            double? knownOriginalBalance = null, double tolerance = .02, IEnumerable<PositionVolumeProof> confirmedFillVolumes = null)
        {
            if (state == null || state.Version != 1 || state.ClosedFingerprints == null || state.Intents == null || state.Backoffs == null || state.PendingCloses == null || state.ObservedPositionVolumes == null)
                return LedgerSnapshot.Fault("PERSISTENT_STATE_INVALID");
            if (string.IsNullOrWhiteSpace(accountIdentity) || !Clock(now) || !Finite(tolerance) || tolerance < 0)
                return LedgerSnapshot.Fault("SNAPSHOT_IDENTITY_OR_CLOCK_INVALID");
            if (!string.IsNullOrEmpty(state.AccountIdentity) && state.AccountIdentity != accountIdentity)
                return LedgerSnapshot.Fault("ACCOUNT_IDENTITY_CHANGED");
            if (!string.IsNullOrEmpty(state.IntegrityFault)) return LedgerSnapshot.Fault(state.IntegrityFault);
            if (state.LastReconciledUtc != DateTime.MinValue && now < state.LastReconciledUtc)
                return LedgerSnapshot.Wait("BROKER_CLOCK_BEHIND_LAST_SNAPSHOT");
            if (!Positive(balanceBefore) || !Positive(balanceAfter) || !Positive(equity))
                return LedgerSnapshot.Wait("ACCOUNT_VALUES_UNAVAILABLE");
            if (Math.Abs(balanceBefore - balanceAfter) > tolerance)
                return LedgerSnapshot.Wait("BALANCE_CHANGED_DURING_READ");
            if (closedDeals == null || openPositions == null) return LedgerSnapshot.Wait("BROKER_COLLECTION_UNAVAILABLE");
            ClosedDeal[] deals; OpenExposure[] open;
            try { deals = closedDeals.ToArray(); open = openPositions.ToArray(); }
            catch { return LedgerSnapshot.Wait("BROKER_COLLECTION_READ_EXCEPTION"); }

            var fingerprints = new Dictionary<string, string>(); bool cashAdjustment = false;
            var positions = new Dictionary<long, OpenExposure>();
            foreach (var d in deals)
            {
                if (d.DealId <= 0 || d.PositionId <= 0 || string.IsNullOrWhiteSpace(d.Symbol) ||
                    !Clock(d.EntryUtc) || !Clock(d.CloseUtc) || d.EntryUtc > d.CloseUtc || !Finite(d.Net) || !Positive(d.Units))
                    return LedgerSnapshot.Fault("CLOSED_DEAL_INVALID");
                if (d.CloseUtc > now) return LedgerSnapshot.Wait("HISTORY_CLOCK_AHEAD");
                string id = d.DealId.ToString(CultureInfo.InvariantCulture), fingerprint = Fingerprint(d);
                if (fingerprints.TryGetValue(id, out var prior))
                    return prior == fingerprint ? LedgerSnapshot.Wait("DUPLICATE_HISTORY_SNAPSHOT") : LedgerSnapshot.Fault("DEAL_ID_COLLISION");
                fingerprints[id] = fingerprint;
                if (state.ClosedFingerprints.TryGetValue(id, out var accepted) && accepted != fingerprint)
                {
                    if (!SameIdentity(accepted, fingerprint)) return LedgerSnapshot.Fault("ACCEPTED_DEAL_IDENTITY_MUTATED");
                    // Broker commission/swap corrections may update final net cash.
                    // They are accepted only below after the frozen origin reconciles;
                    // never reduce a previously observed realized high-water mark.
                    cashAdjustment = true;
                }
                if (positions.TryGetValue(d.PositionId, out var position) &&
                    (position.Symbol != d.Symbol || position.EntryUtc != d.EntryUtc))
                    return LedgerSnapshot.Fault("POSITION_IDENTITY_CONFLICT");
                positions[d.PositionId] = new OpenExposure(d.PositionId, d.Symbol, d.EntryUtc);
            }
            // The API may temporarily lag a close or return a shorter history page.
            // Freeze new entries and retry a full snapshot; never infer a new seed.
            if (state.ClosedFingerprints.Keys.Any(id => !fingerprints.ContainsKey(id)))
                return LedgerSnapshot.Wait("ACCEPTED_HISTORY_NOT_YET_VISIBLE");
            var openIds = new HashSet<long>();
            foreach (var p in open)
            {
                if (p.PositionId <= 0 || string.IsNullOrWhiteSpace(p.Symbol) || !Clock(p.EntryUtc) || !Finite(p.Units) || p.Units < 0)
                    return LedgerSnapshot.Fault("OPEN_POSITION_INVALID");
                if (p.EntryUtc > now) return LedgerSnapshot.Wait("POSITION_CLOCK_AHEAD");
                if (!openIds.Add(p.PositionId)) return LedgerSnapshot.Wait("DUPLICATE_OPEN_SNAPSHOT");
                if (positions.TryGetValue(p.PositionId, out var position) &&
                    (position.Symbol != p.Symbol || position.EntryUtc != p.EntryUtc))
                    return LedgerSnapshot.Fault("POSITION_IDENTITY_CONFLICT");
                // Repeated PositionId across close deals AND an open remainder is a
                // legitimate partial close. Count entries by position, cash by deal.
                positions[p.PositionId] = p;
            }
            // Independent volume proof: a confirmed original fill or a reconciled
            // snapshot of open units before any closing rows. Never infer it from closed history alone.
            var volumeProofs = new Dictionary<long, PositionVolumeProof>();
            bool ValidProof(PositionVolumeProof proof) => proof != null && proof.PositionId > 0 &&
                !string.IsNullOrWhiteSpace(proof.Symbol) && Clock(proof.EntryUtc) && Positive(proof.TotalUnits);
            bool MergeProof(PositionVolumeProof proof)
            {
                if (!ValidProof(proof)) return false;
                if (positions.TryGetValue(proof.PositionId, out var identity) &&
                    (identity.Symbol != proof.Symbol || identity.EntryUtc != proof.EntryUtc)) return false;
                if (volumeProofs.TryGetValue(proof.PositionId, out var old) &&
                    (old.Symbol != proof.Symbol || old.EntryUtc != proof.EntryUtc)) return false;
                if (!volumeProofs.ContainsKey(proof.PositionId) || proof.TotalUnits > volumeProofs[proof.PositionId].TotalUnits)
                    volumeProofs[proof.PositionId] = proof;
                return true;
            }
            foreach (var pair in state.ObservedPositionVolumes)
                if (pair.Value == null || pair.Key != pair.Value.PositionId || !MergeProof(pair.Value))
                    return LedgerSnapshot.Fault("POSITION_VOLUME_PROOF_INVALID");
            if (confirmedFillVolumes != null)
                foreach (var proof in confirmedFillVolumes)
                    if (!MergeProof(proof)) return LedgerSnapshot.Fault("CONFIRMED_FILL_VOLUME_CONFLICT");
            foreach (var p in open.Where(x => Positive(x.Units) && !deals.Any(d => d.PositionId == x.PositionId)))
            {
                // Do not add possibly stale open-remainder volume to a newly posted partial close.
                double total = p.Units;
                if (!MergeProof(new PositionVolumeProof { PositionId = p.PositionId, Symbol = p.Symbol, EntryUtc = p.EntryUtc, TotalUnits = total }))
                    return LedgerSnapshot.Fault("OPEN_VOLUME_PROOF_INVALID");
            }
            int recoveredCloses = 0;
            foreach (var pending in state.PendingCloses)
            {
                if (pending == null || pending.PositionId <= 0 || pending.PreviouslyKnownDealIds == null || pending.ExpectedDealId < 0)
                    return LedgerSnapshot.Fault("PENDING_CLOSE_STATE_INVALID");
                if (openIds.Contains(pending.PositionId)) return LedgerSnapshot.Wait("CLOSE_HISTORY_PENDING");
                var rows = deals.Where(d => d.PositionId == pending.PositionId).ToArray();
                bool normalReceipt = rows.Any(d => pending.ExpectedDealId > 0 ? d.DealId == pending.ExpectedDealId :
                    !pending.PreviouslyKnownDealIds.Contains(d.DealId.ToString(CultureInfo.InvariantCulture)));
                bool fullVolume = false;
                if (volumeProofs.TryGetValue(pending.PositionId, out var proof))
                {
                    double closedUnits = rows.Sum(d => d.Units);
                    double unitTolerance = Math.Max(1e-10, proof.TotalUnits * 1e-9);
                    fullVolume = rows.Length > 0 && Finite(closedUnits) && Math.Abs(closedUnits - proof.TotalUnits) <= unitTolerance;
                    // A new partial deal alone cannot release the reservation.
                    if (!fullVolume) return LedgerSnapshot.Wait("CLOSE_HISTORY_PENDING");
                }
                if (!normalReceipt && !fullVolume) return LedgerSnapshot.Wait("CLOSE_HISTORY_PENDING");
                if (!normalReceipt && fullVolume) recoveredCloses++;
            }
            double realized = deals.Sum(d => d.Net);
            if (!Finite(realized)) return LedgerSnapshot.Fault("REALIZED_TOTAL_INVALID");
            bool initialized = !string.IsNullOrEmpty(state.AccountIdentity);
            if (initialized && (!Positive(state.OriginBalance) || !Positive(state.RealizedPeak)))
                return LedgerSnapshot.Fault("PERSISTENT_BASELINE_INVALID");
            double origin = initialized ? state.OriginBalance : knownOriginalBalance ?? (balanceBefore - realized);
            if (!Positive(origin)) return LedgerSnapshot.Fault("ORIGINAL_BALANCE_INVALID");
            if (knownOriginalBalance.HasValue && (!Positive(knownOriginalBalance.Value) || Math.Abs(origin - knownOriginalBalance.Value) > tolerance))
                return LedgerSnapshot.Wait("CASH_BASELINE_CHANGED");
            double expected = origin + realized;
            if (!Finite(expected) || Math.Abs(expected - balanceBefore) > tolerance)
                return LedgerSnapshot.Wait("BALANCE_HISTORY_OR_CASH_RECONCILIATION_PENDING");

            double running = origin, peak = Math.Max(origin, initialized ? state.RealizedPeak : origin);
            double today = 0, week = 0;
            foreach (var d in deals.OrderBy(d => d.CloseUtc).ThenBy(d => d.DealId))
            {
                running += d.Net; peak = Math.Max(peak, running);
                if (d.CloseUtc.Date == now.Date) today += d.Net;
                if (Monday(d.CloseUtc) == Monday(now)) week += d.Net;
            }
            double dayStart = expected - today;
            if (!Positive(running) || !Positive(peak) || !Positive(dayStart)) return LedgerSnapshot.Fault("REPLAY_CAPITAL_INVALID");
            var result = new LedgerSnapshot
            {
                Valid = true, Reason = cashAdjustment ? "RECONCILED_CASH_ADJUSTMENT" : initialized ? "RECONCILED" : knownOriginalBalance.HasValue ? "RECONCILED_KNOWN_ORIGIN" : "RECONCILED_INFERRED_ORIGIN",
                OriginBalance = origin, Balance = expected, Peak = peak, DayStart = dayStart, DayNet = today, WeekNet = week,
                RecoveredAlreadyRecordedCloses = recoveredCloses,
                DayEntries = positions.Values.Count(p => p.EntryUtc.Date == now.Date),
                WeekEntries = positions.Values.Count(p => Monday(p.EntryUtc) == Monday(now)), TotalPositions = positions.Count
            };
            // Commit only a complete reconciled snapshot. Failed reads never change risk origin.
            state.AccountIdentity = accountIdentity; state.OriginBalance = origin; state.RealizedPeak = peak;
            state.LastReconciledUtc = now; state.ClosedFingerprints = fingerprints;
            state.ObservedPositionVolumes = volumeProofs;
            state.LastReconciledOpenIds = openIds.OrderBy(x => x).ToList();
            state.PendingCloses.Clear();
            return result;
        }
    }

    public enum IntentStatus { Prepared, Ambiguous, ConfirmedRejected, Filled }
    public sealed class OrderIntent
    {
        public string Token { get; set; } = "";
        public string SignalKey { get; set; } = "";
        public string Symbol { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public IntentStatus Status { get; set; }
        public int Attempt { get; set; }
        public long PositionId { get; set; }
        public string LastError { get; set; } = "";
    }
    public sealed class SymbolBackoff
    {
        public string Symbol { get; set; } = "";
        public int ConsecutiveRejects { get; set; }
        public DateTime LastRejectedUtc { get; set; }
        public DateTime UntilUtc { get; set; }
        public string Error { get; set; } = "";
    }
    public readonly struct OrderReceipt
    {
        public readonly string Token;
        public readonly long PositionId;
        public OrderReceipt(string token, long positionId) { Token = token; PositionId = positionId; }
    }

    public sealed class ExecutionCoordinator
    {
        private readonly ExecutionState _state;
        public ExecutionCoordinator(ExecutionState state) { _state = state ?? throw new ArgumentNullException(nameof(state)); }
        private static bool Pending(OrderIntent x) => x.Status == IntentStatus.Prepared || x.Status == IntentStatus.Ambiguous;
        public int UnresolvedCount => _state.Intents == null ? 1 : _state.Intents.Count(x => x != null && Pending(x));
        private string StateGate(DateTime now)
        {
            if (now.Kind == DateTimeKind.Local || now == DateTime.MinValue) return "INVALID_CLOCK";
            if (_state.Version != 1 || _state.Intents == null || _state.Backoffs == null || _state.ObservedReceipts == null) return "PERSISTENT_STATE_INVALID";
            if (!string.IsNullOrEmpty(_state.IntegrityFault)) return _state.IntegrityFault;
            if (_state.Intents.Any(x => x == null || string.IsNullOrWhiteSpace(x.Token) || string.IsNullOrWhiteSpace(x.Symbol) ||
                    string.IsNullOrWhiteSpace(x.SignalKey) || x.Attempt < 1 || !Enum.IsDefined(typeof(IntentStatus), x.Status)) ||
                _state.Intents.GroupBy(x => x.Token).Any(g => g.Count() != 1)) return "ORDER_STATE_CORRUPT";
            if (_state.Backoffs.Any(x => x == null || string.IsNullOrWhiteSpace(x.Symbol) || x.ConsecutiveRejects < 0) ||
                _state.Backoffs.GroupBy(x => x.Symbol).Any(g => g.Count() != 1)) return "BACKOFF_STATE_CORRUPT";
            if (UnresolvedCount != 0) return "EXECUTION_RECONCILIATION_WAIT";
            return "CLEAR";
        }
        public string Gate(bool isLive, DateTime now, string symbol, string signalKey,
            int daily, int weekly, int maxDaily, int maxWeekly)
        {
            if (isLive) return "LIVE_ACCOUNT_BLOCKED";
            string gate = StateGate(now); if (gate != "CLEAR") return gate;
            if (string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(signalKey)) return "SIGNAL_IDENTITY_INVALID";
            if (daily < 0 || weekly < 0 || maxDaily <= 0 || maxWeekly <= 0) return "ENTRY_COUNTS_INVALID";
            if (daily >= maxDaily) return "DAILY_ENTRY_CAP";
            if (weekly >= maxWeekly) return "WEEKLY_ENTRY_CAP";
            if (_state.Intents.Any(x => x.SignalKey == signalKey && x.Status == IntentStatus.Filled)) return "SIGNAL_ALREADY_FILLED";
            if (_state.ObservedReceipts.ContainsKey(NextToken(symbol, signalKey, NextAttempt(signalKey)))) return "SIGNAL_PREVIOUSLY_OBSERVED_IN_BROKER";
            if (_state.Backoffs.Any(x => x.Symbol == symbol && now < x.UntilUtc)) return "SYMBOL_RETRY_BACKOFF";
            return "CLEAR";
        }
        private int NextAttempt(string signalKey) => _state.Intents.Where(x => x.SignalKey == signalKey).Select(x => x.Attempt).DefaultIfEmpty(0).Max() + 1;
        private string NextToken(string symbol, string signalKey, int attempt)
        {
            using var sha = SHA256.Create();
            string material = _state.AccountIdentity + "|" + symbol + "|" + signalKey + "|" + attempt.ToString(CultureInfo.InvariantCulture);
            return "UAI" + Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(material))).Substring(0, 24);
        }
        public bool TryBegin(bool isLive, DateTime now, string symbol, string signalKey,
            int daily, int weekly, int maxDaily, int maxWeekly, out OrderIntent intent, out string reason)
        {
            intent = null; reason = Gate(isLive, now, symbol, signalKey, daily, weekly, maxDaily, maxWeekly);
            if (reason != "CLEAR") return false;
            int attempt = NextAttempt(signalKey);
            string token = NextToken(symbol, signalKey, attempt);
            intent = new OrderIntent { Token = token, SignalKey = signalKey, Symbol = symbol, CreatedUtc = now,
                UpdatedUtc = now, Status = IntentStatus.Prepared, Attempt = attempt };
            _state.Intents.Add(intent); reason = "PREPARED_PERSIST_BEFORE_SEND"; return true;
        }
        private OrderIntent Find(string token) => _state.Intents.SingleOrDefault(x => x.Token == token);
        // The adapter may use this ONLY when it knows the broker API was never
        // invoked (for example, a failed pre-send storage write). It is not a
        // timeout-recovery shortcut and cannot cancel an ambiguous/filled send.
        public bool AbortBeforeSend(string token, DateTime now)
        {
            var intent = Find(token);
            if (intent == null || intent.Status != IntentStatus.Prepared || now.Kind == DateTimeKind.Local || now < intent.CreatedUtc) return false;
            intent.Status = IntentStatus.ConfirmedRejected; intent.LastError = "LOCAL_NOT_SUBMITTED"; intent.UpdatedUtc = now; return true;
        }
        public bool MarkFilled(string token, long positionId, DateTime now)
        {
            var intent = Find(token);
            if (intent == null || positionId <= 0 || now.Kind == DateTimeKind.Local || now < intent.CreatedUtc) return false;
            if (intent.Status == IntentStatus.Filled && intent.PositionId != positionId)
            { _state.IntegrityFault = "DUPLICATE_BROKER_FILL_FOR_TOKEN"; return false; }
            if (intent.Status == IntentStatus.ConfirmedRejected)
                _state.IntegrityFault = "FILL_AFTER_CONFIRMED_NO_FILL";
            intent.Status = IntentStatus.Filled; intent.PositionId = positionId; intent.UpdatedUtc = now; intent.LastError = "";
            _state.ObservedReceipts[token] = positionId;
            _state.Backoffs.RemoveAll(x => x.Symbol == intent.Symbol); return true;
        }
        // Only these explicit server rejection classes may be called definitive no-fill.
        // A timeout, exception, disconnection or technical error remains ambiguous even
        // when a local positions snapshot is unchanged: absence is not a broker receipt.
        public static bool KnownNoFillError(string error) => error == "BadVolume" || error == "InvalidStopLossTakeProfit" ||
            error == "MarketClosed" || error == "NoMoney" || error == "NoTradingPermission" || error == "UnknownSymbol" || error == "InvalidRequest";
        public bool MarkRejected(string token, string error, bool definitiveNoFill, DateTime now)
        {
            var intent = Find(token);
            if (intent == null || intent.Status == IntentStatus.Filled || now.Kind == DateTimeKind.Local || now < intent.CreatedUtc) return false;
            intent.LastError = error ?? "UNKNOWN"; intent.UpdatedUtc = now;
            if (!definitiveNoFill || !KnownNoFillError(error)) { intent.Status = IntentStatus.Ambiguous; return true; }
            intent.Status = IntentStatus.ConfirmedRejected;
            var backoff = _state.Backoffs.FirstOrDefault(x => x.Symbol == intent.Symbol);
            if (backoff == null) { backoff = new SymbolBackoff { Symbol = intent.Symbol }; _state.Backoffs.Add(backoff); }
            if (now - backoff.LastRejectedUtc > TimeSpan.FromHours(1)) backoff.ConsecutiveRejects = 0;
            backoff.ConsecutiveRejects = Math.Min(10, backoff.ConsecutiveRejects + 1);
            int seconds = error == "NoTradingPermission" ? 120 : error == "NoMoney" ? 30 : 60;
            double wait = Math.Min(900, seconds * Math.Pow(2, backoff.ConsecutiveRejects - 1));
            DateTime until = now.AddSeconds(wait);
            if (until > backoff.UntilUtc) backoff.UntilUtc = until;
            backoff.LastRejectedUtc = now; backoff.Error = error; return true;
        }
        public int ReconcileReceipts(IEnumerable<OrderReceipt> receipts, DateTime now)
        {
            if (receipts == null) return 0;
            int resolved = 0;
            foreach (var group in receipts.Where(x => !string.IsNullOrWhiteSpace(x.Token) && x.PositionId > 0).GroupBy(x => x.Token))
            {
                var ids = group.Select(x => x.PositionId).Distinct().ToArray();
                if (ids.Length != 1) { _state.IntegrityFault = "DUPLICATE_BROKER_FILL_FOR_TOKEN"; continue; }
                if (_state.ObservedReceipts.TryGetValue(group.Key, out var seen) && seen != ids[0])
                { _state.IntegrityFault = "DUPLICATE_BROKER_FILL_FOR_TOKEN"; continue; }
                _state.ObservedReceipts[group.Key] = ids[0];
                var intent = Find(group.Key); if (intent == null) continue;
                bool wasPending = Pending(intent);
                if (MarkFilled(intent.Token, ids[0], now) && wasPending) resolved++;
            }
            return resolved;
        }
    }
}
