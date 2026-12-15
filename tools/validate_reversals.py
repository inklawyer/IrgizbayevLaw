import sqlite3, pathlib, tempfile
root = pathlib.Path(__file__).resolve().parents[1]
schema = (root / "src/IrgizbayevLaw.Infrastructure/Database/schema.sql").read_text()
with tempfile.NamedTemporaryFile(suffix=".db") as f:
    con = sqlite3.connect(f.name)
    con.execute("PRAGMA foreign_keys=ON")
    con.executescript(schema)
    tables = {r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='table'")}
    assert {"PaymentReversals", "TransferReversals"} <= tables
    triggers = {r[0] for r in con.execute("SELECT name FROM sqlite_master WHERE type='trigger'")}
    assert {"TR_PaymentReversal_Check", "TR_TransferReversal_Check", "TR_PaymentReversal_NoUpdate", "TR_TransferReversal_NoUpdate"} <= triggers
    assert con.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    assert con.execute("PRAGMA foreign_key_check").fetchall() == []
    print(f"reversal_schema: ok; tables: {len(tables)}; triggers: {len(triggers)}")
    con.close()
