"""Synthetic fixture tests; none of these events came from a broker."""
import importlib.util,json,tempfile,unittest
from pathlib import Path
spec=importlib.util.spec_from_file_location("analyzer",Path(__file__).with_name("analyze_evidence.py"))
mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod)

class EvidenceAnalysisTests(unittest.TestCase):
    def event(self,seq=1,source="SYNTHETIC_RUNTIME_TEST",session="s1",account="test-account",deal=1,position=1,net=2,open_=False,when="2026-01-01T12:00:00Z",kind="closed_deal"):
        return {"schema":mod.SCHEMA,"source":source,"session":session,"sequence":seq,"accountKey":account,"utc":when,"eventType":kind,
            "data":{"dealId":deal,"positionId":position,"closeUtc":when,"currency":"USD","gross":net+.1,"commission":-.1,"swap":0,
                    "net":net,"positionStillOpen":open_}}
    def run_case(self,events):
        with tempfile.TemporaryDirectory() as name:
            p=Path(name)/"fixture.log";p.write_text("\n".join("2026 INFO UAI_EVIDENCE "+json.dumps(e) for e in events))
            return mod.analyze([p],Path(name)/"out")
    def test_duplicate_event_not_double_counted(self):
        e=self.event();r=self.run_case([e,e])
        self.assertEqual(r["unique_events"],1);self.assertEqual(r["groups"][0]["net_realized_deals"],2)
    def test_demo_history_revision_across_sessions(self):
        a=self.event(source="BROKER_DEMO_RUNTIME",net=2)
        b=self.event(source="BROKER_DEMO_RUNTIME",session="s2",net=1.5,when="2026-01-02T12:00:00Z",kind="closed_deal_revision")
        r=self.run_case([a,b]);self.assertEqual(len(r["groups"]),1)
        self.assertEqual(r["groups"][0]["net_realized_deals"],1.5)
        self.assertFalse(r["independently_verified_broker_execution"])
    def test_native_repeated_ids_remain_separate_runs(self):
        r=self.run_case([self.event(source="NATIVE_BACKTEST"),self.event(source="NATIVE_BACKTEST",session="s2")])
        self.assertEqual(len(r["groups"]),2)
    def test_account_sources_do_not_mix(self):
        r=self.run_case([self.event(account="a"),self.event(account="b"),self.event(source="NATIVE_BACKTEST")])
        self.assertEqual(len(r["groups"]),3)
    def test_partial_closes_use_position_outcome(self):
        r=self.run_case([self.event(deal=1,position=9,net=2,open_=True),
            self.event(seq=2,deal=2,position=9,net=-.5,when="2026-01-02T12:00:00Z")])
        g=r["groups"][0];self.assertEqual(g["closed_deals_after_revisions"],2)
        self.assertEqual(g["positions_reported_fully_closed"],1);self.assertEqual(g["expected_net_per_closed_position"],1.5)
    def test_net_reconciliation_and_profit_factor(self):
        r=self.run_case([self.event(net=2),self.event(seq=2,deal=2,position=2,net=-1)])
        g=r["groups"][0];self.assertAlmostEqual(g["net_reconciliation_difference"],0)
        self.assertEqual(g["profit_factor_closed_positions"],2);self.assertEqual(g["win_percent_closed_positions"],50)
    def test_nonfinite_is_flagged_and_excluded(self):
        e=self.event();e["data"]["net"]="NaN";r=self.run_case([e])
        self.assertTrue(r["issues"]);self.assertEqual(r["groups"][0]["closed_deals_after_revisions"],0)
    def test_unknown_account_does_not_merge_sessions(self):
        a=self.event(source="BROKER_DEMO_RUNTIME");b=self.event(source="BROKER_DEMO_RUNTIME",session="s2")
        del a["accountKey"];del b["accountKey"];r=self.run_case([a,b])
        self.assertEqual(len(r["groups"]),2);self.assertTrue(r["issues"])

if __name__=="__main__":unittest.main()
