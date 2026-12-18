using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace cAlgo.Robots.UltimateAI
{
    // Broker/account evidence stays on the user's cTrader host or in its logs.
    // There is no network upload, external service, or account number in this
    // envelope. Files are relative to the platform's designated algo directory:
    // https://help.ctrader.com/ctrader-algo/guides/file-operations/
    // .NET 6 relative System.IO files are supported with AccessRights.None.
    // Cloud intentionally uses logs only; no claim of persistent cloud files.
    public sealed class EvidenceExport
    {
        public const string Schema = "uai.execution-evidence.v1";
        private readonly Action<string> _log;
        private readonly Action<string, string> _append;
        private readonly JsonSerializerOptions _json = new JsonSerializerOptions
        {
            // Invalid broker metrics remain explicitly visible as named strings,
            // rather than making the entire rejection record unserializable.
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        private readonly string _source, _runningMode, _environment, _version, _accountKey;
        private bool _fileEnabled;
        private long _sequence;
        public string SessionId { get; } = Guid.NewGuid().ToString("N");
        public string RelativePath { get; }
        public bool FileEnabled => _fileEnabled;

        public EvidenceExport(string source, string runningMode, string environment, string version,
            DateTime startedUtc, bool allowFile, Action<string> log, Action<string, string> append = null, string accountKey = "")
        {
            if (source != "BROKER_DEMO_RUNTIME" && source != "NATIVE_BACKTEST" && source != "SYNTHETIC_RUNTIME_TEST")
                throw new ArgumentException("Evidence origin must be explicit", nameof(source));
            _source = source; _runningMode = runningMode; _environment = environment; _version = version;
            _accountKey = accountKey;
            _log = log ?? throw new ArgumentNullException(nameof(log));
            RelativePath = Path.Combine("evidence", "uai-" + source.ToLowerInvariant() + "-" +
                startedUtc.ToString("yyyyMMddTHHmmssfff", CultureInfo.InvariantCulture) + "-" + SessionId + ".jsonl");
            _append = append ?? ((path, line) =>
            {
                Directory.CreateDirectory("evidence");
                File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
            });
            _fileEnabled = allowFile && environment != "Cloud";
        }

        public void Write(string eventType, DateTime utc, object data)
        {
            string line;
            try
            {
                line = JsonSerializer.Serialize(new
                {
                    schema = Schema, source = _source, runningMode = _runningMode, environment = _environment,
                    version = _version, accountKey = _accountKey, session = SessionId, sequence = ++_sequence, utc = MathEx.Utc(utc),
                    eventType, data
                }, _json);
            }
            catch (Exception ex)
            {
                Log("UAI EVIDENCE_SERIALIZE_ERROR event=" + eventType + " type=" + ex.GetType().Name);
                return;
            }
            if (_fileEnabled)
            {
                try { _append(RelativePath, line); return; }
                catch (Exception ex)
                {
                    _fileEnabled = false;
                    Log("UAI EVIDENCE_FILE_UNAVAILABLE type=" + ex.GetType().Name + "; subsequent records use structured logs");
                }
            }
            Log("UAI_EVIDENCE " + line);
        }

        // Diagnostics must never turn a confirmed receipt into an ambiguous
        // execution state or disable existing broker protection.
        private void Log(string line) { try { _log(line); } catch { } }
    }
}
