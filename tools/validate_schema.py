from pathlib import Path
import sqlite3

schema = Path(__file__).parents[1] / "src/IrgizbayevLaw.Infrastructure/Database/schema.sql"
connection = sqlite3.connect(":memory:")
connection.execute("PRAGMA foreign_keys = ON")
connection.executescript(schema.read_text(encoding="utf-8"))
print("integrity_check:", connection.execute("PRAGMA integrity_check").fetchone()[0])
violations = connection.execute("PRAGMA foreign_key_check").fetchall()
print("foreign_key_violations:", len(violations))
print("tables:", connection.execute("SELECT count(*) FROM sqlite_master WHERE type=\'table\' AND name NOT LIKE \'sqlite_%\'").fetchone()[0])
print("triggers:", connection.execute("SELECT count(*) FROM sqlite_master WHERE type=\'trigger\'").fetchone()[0])
if violations:
    raise SystemExit(1)
