from pathlib import Path
import sqlite3

schema = Path(__file__).parents[1] / "src/IrgizbayevLaw.Infrastructure/Database/schema.sql"
con = sqlite3.connect(":memory:")
con.execute("PRAGMA foreign_keys=ON")
con.executescript(schema.read_text(encoding="utf-8"))

# Create minimum linked records and verify one-link constraint and history persistence.
con.execute("INSERT INTO Users(UserId, Login, DisplayName, PasswordHash, CreatedAt) VALUES(1,'admin','Администратор','x','2026-12-14T00:00:00Z')")
con.execute("INSERT INTO Clients(ClientId, FullName, CreatedAt, UpdatedAt) VALUES(1,'Тестовый клиент','2026-12-14T00:00:00Z','2026-12-14T00:00:00Z')")
con.execute("INSERT INTO Deadlines(DeadlineId,Title,DueDate,Status,CreatedAt) VALUES(1,'Срок проверки','2026-12-20','Pending','2026-12-14T00:00:00Z')")
con.execute("INSERT INTO DeadlineLinks(DeadlineId,ClientId) VALUES(1,1)")
con.execute("INSERT INTO DeadlineHistory(DeadlineId,OldDueDate,NewDueDate,ChangeDate,ChangeReason,ChangedBy) VALUES(1,'2026-12-20','2026-12-25','2026-12-15T00:00:00Z','Перенос по согласованию',1)")
assert con.execute("SELECT COUNT(*) FROM DeadlineHistory WHERE DeadlineId=1").fetchone()[0] == 1
try:
    con.execute("INSERT INTO DeadlineLinks(DeadlineId,ClientId,CaseId) VALUES(1,1,1)")
    raise AssertionError("DeadlineLinks accepted more than one target")
except sqlite3.IntegrityError:
    pass
assert con.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
assert not con.execute("PRAGMA foreign_key_check").fetchall()
print("deadline_schema_checks: ok")
print("integrity_check: ok")
print("foreign_key_violations: 0")
