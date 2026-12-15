from pathlib import Path
import sqlite3

root = Path(__file__).parents[1]
schema = root / 'src/IrgizbayevLaw.Infrastructure/Database/schema.sql'
con = sqlite3.connect(':memory:')
con.execute('PRAGMA foreign_keys=ON')
con.executescript(schema.read_text(encoding='utf-8'))
con.execute("INSERT INTO Clients(ClientId,FullName,CreatedAt,UpdatedAt) VALUES(1,'Тестовый клиент','2026-12-14','2026-12-14')")
con.execute("INSERT INTO Cases(CaseId,CaseNumber,Year,CategoryCode,SequenceNo,ClientId,Title,CreatedAt,UpdatedAt) VALUES(1,'2026-ГД-001',2026,'ГД',1,1,'Тест','2026-12-14','2026-12-14')")

def scenario(party, amount, rate, share, received='User'):
    con.execute("INSERT INTO FinancialTerms(CaseId,ValidFrom,ContractParty,TaxRateBps,UserShareBps,CreatedAt) VALUES(1,? ,?,?,?,'2026-12-14')", ('2026-12-14',party,rate,share))
    term_id = con.execute('SELECT last_insert_rowid()').fetchone()[0]
    con.execute("INSERT INTO Payments(ClientId,PaymentDate,Amount,ReceivedBy,CreatedAt) VALUES(1,'2026-12-14',?,?, '2026-12-14')",(amount,received))
    payment_id=con.execute('SELECT last_insert_rowid()').fetchone()[0]
    con.execute("INSERT INTO PaymentAllocations(PaymentId,CaseId,Amount,AllocatedAt) VALUES(?,1,?,'2026-12-14')",(payment_id,amount))
    alloc_id=con.execute('SELECT last_insert_rowid()').fetchone()[0]
    deduction=0 if party=='None' else (amount*rate+5000)//10000
    base=amount-deduction
    user=(base*share+5000)//10000
    partner=base-user
    user_tax=deduction if party=='User' else 0
    con.execute("INSERT INTO Distributions(AllocationId,GrossAmount,DeductionAmount,DistributionBase,UserShare,PartnerShare,UserTaxAmount,ContractPartySnapshot,TaxRateBpsSnapshot,UserShareBpsSnapshot,TermsDateSnapshot,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?,?,?,'2026-12-14')",(alloc_id,amount,deduction,base,user,partner,user_tax,party,rate,share,'2026-12-14'))
    con.commit()
    return deduction,base,user,partner,user_tax

assert scenario('User',30_000_000,1000,5000)==(3_000_000,27_000_000,13_500_000,13_500_000,3_000_000)
# separate case avoids same date overlapping terms for the next scenario
con.execute("INSERT INTO Cases(CaseId,CaseNumber,Year,CategoryCode,SequenceNo,ClientId,Title,CreatedAt,UpdatedAt) VALUES(2,'2026-ГД-002',2026,'ГД',2,1,'Тест 2','2026-12-14','2026-12-14')")
con.execute("UPDATE FinancialTerms SET CaseId=2 WHERE FinancialTermsId=1")
assert scenario('Partner',30_000_000,1000,5000)==(3_000_000,27_000_000,13_500_000,13_500_000,0)
con.execute("INSERT INTO Cases(CaseId,CaseNumber,Year,CategoryCode,SequenceNo,ClientId,Title,CreatedAt,UpdatedAt) VALUES(3,'2026-ГД-003',2026,'ГД',3,1,'Тест 3','2026-12-14','2026-12-14')")
con.execute("UPDATE FinancialTerms SET CaseId=3 WHERE FinancialTermsId=2")
assert scenario('None',30_000_000,0,5000)==(0,30_000_000,15_000_000,15_000_000,0)
assert con.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
assert not con.execute('PRAGMA foreign_key_check').fetchall()
print('finance_scenarios: 3 passed')
print('integrity_check: ok')
print('foreign_key_violations: 0')
