PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS Users (
 UserId INTEGER PRIMARY KEY, Login TEXT NOT NULL UNIQUE, DisplayName TEXT NOT NULL,
 PasswordHash TEXT NOT NULL, IsActive INTEGER NOT NULL DEFAULT 1 CHECK(IsActive IN(0,1)), CreatedAt TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS Settings ( SettingKey TEXT PRIMARY KEY, SettingValue TEXT NOT NULL, UpdatedAt TEXT NOT NULL );
CREATE TABLE IF NOT EXISTS Directories (
 DirectoryId INTEGER PRIMARY KEY, DirectoryType TEXT NOT NULL, Code TEXT NOT NULL, Name TEXT NOT NULL,
 SortOrder INTEGER NOT NULL DEFAULT 0, IsActive INTEGER NOT NULL DEFAULT 1 CHECK(IsActive IN(0,1)),
 UNIQUE(DirectoryType,Code), UNIQUE(DirectoryType,Name)
);
CREATE TABLE IF NOT EXISTS Clients (
 ClientId INTEGER PRIMARY KEY, FullName TEXT NOT NULL, Iin TEXT, BirthDate TEXT, Address TEXT, Notes TEXT,
 CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL, IsArchived INTEGER NOT NULL DEFAULT 0 CHECK(IsArchived IN(0,1)),
 CHECK(Iin IS NULL OR (length(Iin)=12 AND Iin NOT GLOB '*[^0-9]*'))
);
CREATE INDEX IF NOT EXISTS IX_Clients_Iin ON Clients(Iin);
CREATE INDEX IF NOT EXISTS IX_Clients_FullName ON Clients(FullName);
CREATE TABLE IF NOT EXISTS ClientContacts (
 ContactId INTEGER PRIMARY KEY, ClientId INTEGER NOT NULL, ContactType TEXT NOT NULL, ContactValue TEXT NOT NULL,
 IsPrimary INTEGER NOT NULL DEFAULT 0 CHECK(IsPrimary IN(0,1)),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS Contracts (
 ContractId INTEGER PRIMARY KEY, ContractNumber TEXT, ContractDate TEXT, ClientId INTEGER NOT NULL,
 SignedBy TEXT NOT NULL CHECK(SignedBy IN('User','Partner')), Amount INTEGER CHECK(Amount IS NULL OR Amount>=0),
 Status TEXT NOT NULL DEFAULT 'Active', FileDocumentId INTEGER, Notes TEXT,
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS Cases (
 CaseId INTEGER PRIMARY KEY, CaseNumber TEXT NOT NULL UNIQUE, Year INTEGER NOT NULL,
 CategoryCode TEXT NOT NULL CHECK(CategoryCode IN('УД','ГД','АД','ИС')), SequenceNo INTEGER NOT NULL,
 ClientId INTEGER NOT NULL, Title TEXT NOT NULL, CourtName TEXT, CaseStatusId INTEGER,
 ContractStatus TEXT NOT NULL DEFAULT 'None' CHECK(ContractStatus IN('None','Planned','Signed')),
 ServicePrice INTEGER NOT NULL DEFAULT 0 CHECK(ServicePrice>=0), CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL,
 IsVoided INTEGER NOT NULL DEFAULT 0 CHECK(IsVoided IN(0,1)), UNIQUE(Year,CategoryCode,SequenceNo),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_Cases_Client ON Cases(ClientId);
CREATE TABLE IF NOT EXISTS Assignments (
 AssignmentId INTEGER PRIMARY KEY, AssignmentNumber TEXT NOT NULL UNIQUE, Year INTEGER NOT NULL, SequenceNo INTEGER NOT NULL,
 ClientId INTEGER NOT NULL, Title TEXT NOT NULL, ServiceTypeId INTEGER, StatusId INTEGER,
 ContractStatus TEXT NOT NULL DEFAULT 'None' CHECK(ContractStatus IN('None','Planned','Signed')),
 ServicePrice INTEGER NOT NULL DEFAULT 0 CHECK(ServicePrice>=0), CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL,
 IsVoided INTEGER NOT NULL DEFAULT 0 CHECK(IsVoided IN(0,1)), UNIQUE(Year,SequenceNo),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_Assignments_Client ON Assignments(ClientId);
CREATE TABLE IF NOT EXISTS ContractLinks (
 ContractLinkId INTEGER PRIMARY KEY, ContractId INTEGER NOT NULL, CaseId INTEGER, AssignmentId INTEGER,
 CHECK((CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 FOREIGN KEY(ContractId) REFERENCES Contracts(ContractId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS CaseParticipants (
 ParticipantId INTEGER PRIMARY KEY, CaseId INTEGER NOT NULL, FullName TEXT NOT NULL, RoleId INTEGER,
 ContactInfo TEXT, Notes TEXT, FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS CaseEvents (
 CaseEventId INTEGER PRIMARY KEY, CaseId INTEGER NOT NULL, EventDate TEXT NOT NULL, EventTypeId INTEGER,
 Description TEXT NOT NULL, FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS Documents (
 DocumentId INTEGER PRIMARY KEY, ClientId INTEGER, OriginalFileName TEXT NOT NULL, StorageRelativePath TEXT NOT NULL UNIQUE,
 MimeType TEXT, FileSize INTEGER NOT NULL DEFAULT 0 CHECK(FileSize>=0), Sha256 TEXT, CreatedAt TEXT NOT NULL,
 IsVoided INTEGER NOT NULL DEFAULT 0 CHECK(IsVoided IN(0,1)),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS DocumentVersions (
 DocumentVersionId INTEGER PRIMARY KEY, DocumentId INTEGER NOT NULL, VersionNo INTEGER NOT NULL,
 StorageRelativePath TEXT NOT NULL UNIQUE, Sha256 TEXT, CreatedAt TEXT NOT NULL, Notes TEXT,
 UNIQUE(DocumentId,VersionNo), FOREIGN KEY(DocumentId) REFERENCES Documents(DocumentId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS DocumentLinks (
 DocumentLinkId INTEGER PRIMARY KEY, DocumentId INTEGER NOT NULL, ClientId INTEGER, CaseId INTEGER, AssignmentId INTEGER, ContractId INTEGER,
 CHECK((ClientId IS NOT NULL)+(CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)+(ContractId IS NOT NULL)=1),
 FOREIGN KEY(DocumentId) REFERENCES Documents(DocumentId) ON DELETE RESTRICT,
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT,
 FOREIGN KEY(ContractId) REFERENCES Contracts(ContractId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS SequenceCounters (
 CounterId INTEGER PRIMARY KEY, CounterType TEXT NOT NULL, Year INTEGER NOT NULL, CategoryCode TEXT NOT NULL DEFAULT '', LastValue INTEGER NOT NULL DEFAULT 0 CHECK(LastValue>=0),
 UNIQUE(CounterType,Year,CategoryCode)
);
CREATE TABLE IF NOT EXISTS DocumentRegistrations (
 RegistrationId INTEGER PRIMARY KEY, DocumentId INTEGER NOT NULL, CaseId INTEGER, AssignmentId INTEGER,
 RegistrationNumber TEXT NOT NULL UNIQUE, Direction TEXT NOT NULL CHECK(Direction IN('Incoming','Outgoing','Other')),
 RegistrationDate TEXT NOT NULL, DocumentDate TEXT, DocumentTypeId INTEGER, SenderRecipient TEXT, DeliveryMethodId INTEGER,
 Notes TEXT, SequenceNo INTEGER NOT NULL CHECK(SequenceNo>0),
 CHECK((CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 FOREIGN KEY(DocumentId) REFERENCES Documents(DocumentId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX IF NOT EXISTS UX_DocReg_CaseSeq ON DocumentRegistrations(CaseId,SequenceNo) WHERE CaseId IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS UX_DocReg_AssignmentSeq ON DocumentRegistrations(AssignmentId,SequenceNo) WHERE AssignmentId IS NOT NULL;

CREATE TABLE IF NOT EXISTS FinancialTerms (
 FinancialTermsId INTEGER PRIMARY KEY, CaseId INTEGER, AssignmentId INTEGER,
 ValidFrom TEXT NOT NULL, ValidTo TEXT, ContractParty TEXT NOT NULL CHECK(ContractParty IN('User','Partner','None')),
 TaxRateBps INTEGER NOT NULL DEFAULT 0 CHECK(TaxRateBps BETWEEN 0 AND 10000),
 UserShareBps INTEGER NOT NULL DEFAULT 5000 CHECK(UserShareBps BETWEEN 0 AND 10000),
 CreatedAt TEXT NOT NULL, CreatedBy INTEGER,
 CHECK((CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 CHECK(ValidTo IS NULL OR ValidTo>=ValidFrom),
 CHECK((ContractParty='None' AND TaxRateBps=0) OR (ContractParty IN('User','Partner'))),
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT,
 FOREIGN KEY(CreatedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_FinancialTerms_Case ON FinancialTerms(CaseId,ValidFrom);
CREATE INDEX IF NOT EXISTS IX_FinancialTerms_Assignment ON FinancialTerms(AssignmentId,ValidFrom);
CREATE TABLE IF NOT EXISTS Payments (
 PaymentId INTEGER PRIMARY KEY, ClientId INTEGER NOT NULL, PaymentDate TEXT NOT NULL,
 Amount INTEGER NOT NULL CHECK(Amount>0), ReceivedBy TEXT NOT NULL CHECK(ReceivedBy IN('User','Partner')),
 PaymentMethodId INTEGER, ReferenceNumber TEXT, Notes TEXT, CreatedAt TEXT NOT NULL,
 IsReversed INTEGER NOT NULL DEFAULT 0 CHECK(IsReversed IN(0,1)),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS PaymentAllocations (
 AllocationId INTEGER PRIMARY KEY, PaymentId INTEGER NOT NULL, CaseId INTEGER, AssignmentId INTEGER,
 Amount INTEGER NOT NULL CHECK(Amount>0), AllocatedAt TEXT NOT NULL,
 CHECK((CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 FOREIGN KEY(PaymentId) REFERENCES Payments(PaymentId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS IX_Allocations_Payment ON PaymentAllocations(PaymentId);
CREATE TABLE IF NOT EXISTS Distributions (
 DistributionId INTEGER PRIMARY KEY, AllocationId INTEGER NOT NULL UNIQUE,
 GrossAmount INTEGER NOT NULL CHECK(GrossAmount>0), DeductionAmount INTEGER NOT NULL CHECK(DeductionAmount>=0),
 DistributionBase INTEGER NOT NULL CHECK(DistributionBase>=0), UserShare INTEGER NOT NULL CHECK(UserShare>=0),
 PartnerShare INTEGER NOT NULL CHECK(PartnerShare>=0), UserTaxAmount INTEGER NOT NULL CHECK(UserTaxAmount>=0),
 ContractPartySnapshot TEXT NOT NULL CHECK(ContractPartySnapshot IN('User','Partner','None')),
 TaxRateBpsSnapshot INTEGER NOT NULL, UserShareBpsSnapshot INTEGER NOT NULL,
 TermsDateSnapshot TEXT NOT NULL, CreatedAt TEXT NOT NULL,
 CHECK(GrossAmount=DeductionAmount+DistributionBase),
 CHECK(DistributionBase=UserShare+PartnerShare),
 CHECK(UserTaxAmount<=DeductionAmount),
 FOREIGN KEY(AllocationId) REFERENCES PaymentAllocations(AllocationId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS Transfers (
 TransferId INTEGER PRIMARY KEY, TransferDate TEXT NOT NULL,
 FromParty TEXT NOT NULL CHECK(FromParty IN('User','Partner')),
 ToParty TEXT NOT NULL CHECK(ToParty IN('User','Partner')),
 Amount INTEGER NOT NULL CHECK(Amount>0), Notes TEXT, CreatedAt TEXT NOT NULL,
 CHECK(FromParty<>ToParty)
);
CREATE TABLE IF NOT EXISTS TransferAllocations (
 TransferAllocationId INTEGER PRIMARY KEY, TransferId INTEGER NOT NULL, DistributionId INTEGER NOT NULL,
 Amount INTEGER NOT NULL CHECK(Amount>0), CreatedAt TEXT NOT NULL,
 FOREIGN KEY(TransferId) REFERENCES Transfers(TransferId) ON DELETE RESTRICT,
 FOREIGN KEY(DistributionId) REFERENCES Distributions(DistributionId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS Adjustments (
 AdjustmentId INTEGER PRIMARY KEY, RelatedObjectType TEXT NOT NULL, RelatedObjectId INTEGER NOT NULL,
 AdjustmentType TEXT NOT NULL, Amount INTEGER NOT NULL CHECK(Amount>=0), Reason TEXT NOT NULL,
 ReversesAdjustmentId INTEGER, CreatedAt TEXT NOT NULL, CreatedBy INTEGER,
 FOREIGN KEY(ReversesAdjustmentId) REFERENCES Adjustments(AdjustmentId) ON DELETE RESTRICT,
 FOREIGN KEY(CreatedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
);

CREATE TABLE IF NOT EXISTS PaymentReversals (
 PaymentReversalId INTEGER PRIMARY KEY, PaymentId INTEGER NOT NULL UNIQUE,
 ReversalDate TEXT NOT NULL, Reason TEXT NOT NULL CHECK(length(trim(Reason))>0), CreatedAt TEXT NOT NULL,
 FOREIGN KEY(PaymentId) REFERENCES Payments(PaymentId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS TransferReversals (
 TransferReversalId INTEGER PRIMARY KEY, TransferId INTEGER NOT NULL UNIQUE,
 ReversalDate TEXT NOT NULL, Reason TEXT NOT NULL CHECK(length(trim(Reason))>0), CreatedAt TEXT NOT NULL,
 FOREIGN KEY(TransferId) REFERENCES Transfers(TransferId) ON DELETE RESTRICT
);
CREATE TRIGGER IF NOT EXISTS TR_PaymentReversal_NoUpdate BEFORE UPDATE ON PaymentReversals BEGIN SELECT RAISE(ABORT,'Reversals are immutable'); END;
CREATE TRIGGER IF NOT EXISTS TR_PaymentReversal_NoDelete BEFORE DELETE ON PaymentReversals BEGIN SELECT RAISE(ABORT,'Reversals cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_TransferReversal_NoUpdate BEFORE UPDATE ON TransferReversals BEGIN SELECT RAISE(ABORT,'Reversals are immutable'); END;
CREATE TRIGGER IF NOT EXISTS TR_TransferReversal_NoDelete BEFORE DELETE ON TransferReversals BEGIN SELECT RAISE(ABORT,'Reversals cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_PaymentReversal_Check BEFORE INSERT ON PaymentReversals BEGIN
 SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM Payments WHERE PaymentId=NEW.PaymentId) THEN RAISE(ABORT,'Payment not found') END;
 SELECT CASE WHEN EXISTS(
  SELECT 1 FROM PaymentAllocations pa JOIN Distributions d ON d.AllocationId=pa.AllocationId
  JOIN TransferAllocations ta ON ta.DistributionId=d.DistributionId
  JOIN Transfers t ON t.TransferId=ta.TransferId
  WHERE pa.PaymentId=NEW.PaymentId AND NOT EXISTS(SELECT 1 FROM TransferReversals tr WHERE tr.TransferId=t.TransferId)
 ) THEN RAISE(ABORT,'Reverse related partner transfers first') END;
END;
CREATE TRIGGER IF NOT EXISTS TR_TransferReversal_Check BEFORE INSERT ON TransferReversals BEGIN
 SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM Transfers WHERE TransferId=NEW.TransferId) THEN RAISE(ABORT,'Transfer not found') END;
END;

CREATE TABLE IF NOT EXISTS Deadlines (
 DeadlineId INTEGER PRIMARY KEY, Title TEXT NOT NULL, Description TEXT, StartDate TEXT, DueDate TEXT NOT NULL,
 Status TEXT NOT NULL CHECK(Status IN('Pending','InProgress','Completed','Overdue','Cancelled')),
 ResponsibleUserId INTEGER, ReminderSettings TEXT, CreatedAt TEXT NOT NULL, CompletedAt TEXT,
 FOREIGN KEY(ResponsibleUserId) REFERENCES Users(UserId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS DeadlineLinks (
 DeadlineLinkId INTEGER PRIMARY KEY, DeadlineId INTEGER NOT NULL, ClientId INTEGER, CaseId INTEGER, AssignmentId INTEGER,
 CHECK((ClientId IS NOT NULL)+(CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 FOREIGN KEY(DeadlineId) REFERENCES Deadlines(DeadlineId) ON DELETE RESTRICT,
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS DeadlineHistory (
 HistoryId INTEGER PRIMARY KEY, DeadlineId INTEGER NOT NULL, OldDueDate TEXT, NewDueDate TEXT NOT NULL,
 ChangeDate TEXT NOT NULL, ChangeReason TEXT, ChangedBy INTEGER,
 FOREIGN KEY(DeadlineId) REFERENCES Deadlines(DeadlineId) ON DELETE RESTRICT,
 FOREIGN KEY(ChangedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS InteractionHistory (
 InteractionId INTEGER PRIMARY KEY, ClientId INTEGER, CaseId INTEGER, AssignmentId INTEGER,
 InteractionType TEXT NOT NULL, InteractionDate TEXT NOT NULL, Description TEXT NOT NULL, CreatedAt TEXT NOT NULL, CreatedBy INTEGER,
 CHECK((ClientId IS NOT NULL)+(CaseId IS NOT NULL)+(AssignmentId IS NOT NULL)=1),
 FOREIGN KEY(ClientId) REFERENCES Clients(ClientId) ON DELETE RESTRICT,
 FOREIGN KEY(CaseId) REFERENCES Cases(CaseId) ON DELETE RESTRICT,
 FOREIGN KEY(AssignmentId) REFERENCES Assignments(AssignmentId) ON DELETE RESTRICT,
 FOREIGN KEY(CreatedBy) REFERENCES Users(UserId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS ActivityLog (
 ActivityId INTEGER PRIMARY KEY, EventDate TEXT NOT NULL, UserId INTEGER, ActionType TEXT NOT NULL,
 ObjectType TEXT NOT NULL, ObjectId INTEGER, Description TEXT,
 FOREIGN KEY(UserId) REFERENCES Users(UserId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS BackupHistory (
 BackupId INTEGER PRIMARY KEY, BackupDate TEXT NOT NULL, BackupPath TEXT NOT NULL,
 BackupType TEXT NOT NULL CHECK(BackupType IN('Full','DatabaseOnly')),
 DatabaseVersion INTEGER NOT NULL, FileCount INTEGER NOT NULL DEFAULT 0 CHECK(FileCount>=0),
 BackupSize INTEGER NOT NULL DEFAULT 0 CHECK(BackupSize>=0),
 BackupStatus TEXT NOT NULL CHECK(BackupStatus IN('Created','Verified','Failed','Restored')), Notes TEXT
);
CREATE TABLE IF NOT EXISTS DestructionRecords (
 DestructionRecordId INTEGER PRIMARY KEY, ActNumber TEXT NOT NULL UNIQUE, PeriodFrom TEXT NOT NULL, PeriodTo TEXT NOT NULL,
 DestructionDate TEXT NOT NULL, LegalBasis TEXT NOT NULL, Reason TEXT, PerformedBy INTEGER,
 DestructionMethod TEXT NOT NULL, ActFilePath TEXT,
 Status TEXT NOT NULL CHECK(Status IN('Draft','Approved','Completed','Cancelled')),
 FOREIGN KEY(PerformedBy) REFERENCES Users(UserId) ON DELETE RESTRICT,
 CHECK(PeriodTo>=PeriodFrom)
);
CREATE TABLE IF NOT EXISTS DestructionItems (
 DestructionItemId INTEGER PRIMARY KEY, DestructionRecordId INTEGER NOT NULL,
 ObjectType TEXT NOT NULL, ObjectId INTEGER NOT NULL, ObjectDescription TEXT NOT NULL,
 Outcome TEXT NOT NULL CHECK(Outcome IN('Pending','Destroyed','Excluded')),
 ExclusionReason TEXT, FOREIGN KEY(DestructionRecordId) REFERENCES DestructionRecords(DestructionRecordId) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS SchemaMigrations (
 MigrationId INTEGER PRIMARY KEY, Version INTEGER NOT NULL UNIQUE, MigrationName TEXT NOT NULL,
 AppliedAt TEXT NOT NULL, Checksum TEXT NOT NULL
);

-- Cross-record consistency and immutable posted financial history.
CREATE TRIGGER IF NOT EXISTS TR_Allocation_Client_Insert BEFORE INSERT ON PaymentAllocations BEGIN
 SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM Payments p WHERE p.PaymentId=NEW.PaymentId AND p.IsReversed=0)
 THEN RAISE(ABORT,'Payment missing or reversed') END;
 SELECT CASE WHEN NEW.CaseId IS NOT NULL AND (SELECT ClientId FROM Cases WHERE CaseId=NEW.CaseId)<>(SELECT ClientId FROM Payments WHERE PaymentId=NEW.PaymentId)
 THEN RAISE(ABORT,'Payment and case clients differ') END;
 SELECT CASE WHEN NEW.AssignmentId IS NOT NULL AND (SELECT ClientId FROM Assignments WHERE AssignmentId=NEW.AssignmentId)<>(SELECT ClientId FROM Payments WHERE PaymentId=NEW.PaymentId)
 THEN RAISE(ABORT,'Payment and assignment clients differ') END;
 SELECT CASE WHEN (SELECT COALESCE(SUM(Amount),0) FROM PaymentAllocations WHERE PaymentId=NEW.PaymentId)+NEW.Amount>(SELECT Amount FROM Payments WHERE PaymentId=NEW.PaymentId)
 THEN RAISE(ABORT,'Allocations exceed payment amount') END;
END;
CREATE TRIGGER IF NOT EXISTS TR_Allocation_NoUpdate BEFORE UPDATE ON PaymentAllocations BEGIN SELECT RAISE(ABORT,'Allocations are immutable; use correction'); END;
CREATE TRIGGER IF NOT EXISTS TR_Allocation_NoDelete BEFORE DELETE ON PaymentAllocations BEGIN SELECT RAISE(ABORT,'Allocations cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_Payment_NoDelete BEFORE DELETE ON Payments BEGIN SELECT RAISE(ABORT,'Payments cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_Payment_NoUpdate BEFORE UPDATE ON Payments BEGIN SELECT RAISE(ABORT,'Payments are immutable; use reversal'); END;
CREATE TRIGGER IF NOT EXISTS TR_Distribution_Validate BEFORE INSERT ON Distributions BEGIN
 SELECT CASE WHEN NEW.GrossAmount<>(SELECT Amount FROM PaymentAllocations WHERE AllocationId=NEW.AllocationId)
 THEN RAISE(ABORT,'Distribution gross differs from allocation') END;
 SELECT CASE WHEN NEW.DeductionAmount<>(NEW.GrossAmount*NEW.TaxRateBpsSnapshot+5000)/10000
 THEN RAISE(ABORT,'Deduction does not match tax rate snapshot') END;
 SELECT CASE WHEN NEW.ContractPartySnapshot='None' AND (NEW.TaxRateBpsSnapshot<>0 OR NEW.DeductionAmount<>0)
 THEN RAISE(ABORT,'No-contract operation cannot have tax deduction') END;
 SELECT CASE WHEN NEW.UserTaxAmount<>CASE WHEN NEW.ContractPartySnapshot='User' THEN NEW.DeductionAmount ELSE 0 END
 THEN RAISE(ABORT,'User tax snapshot is inconsistent') END;
 SELECT CASE WHEN NEW.UserShareBpsSnapshot NOT BETWEEN 0 AND 10000 THEN RAISE(ABORT,'Invalid user share') END;
 SELECT CASE WHEN NEW.UserShare<>(NEW.DistributionBase*NEW.UserShareBpsSnapshot+5000)/10000
 THEN RAISE(ABORT,'User share does not match share snapshot') END;
 SELECT CASE WHEN NEW.PartnerShare<>NEW.DistributionBase-NEW.UserShare
 THEN RAISE(ABORT,'Partner share must receive rounding remainder') END;
END;
CREATE TRIGGER IF NOT EXISTS TR_Distribution_NoUpdate BEFORE UPDATE ON Distributions BEGIN SELECT RAISE(ABORT,'Distributions are immutable; use correction'); END;
CREATE TRIGGER IF NOT EXISTS TR_Distribution_NoDelete BEFORE DELETE ON Distributions BEGIN SELECT RAISE(ABORT,'Distributions cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_TransferAllocation_Check BEFORE INSERT ON TransferAllocations BEGIN
 SELECT CASE WHEN (SELECT FromParty FROM Transfers WHERE TransferId=NEW.TransferId) IS NULL THEN RAISE(ABORT,'Transfer not found') END;
 SELECT CASE WHEN (SELECT COALESCE(SUM(Amount),0) FROM TransferAllocations WHERE TransferId=NEW.TransferId)+NEW.Amount>(SELECT Amount FROM Transfers WHERE TransferId=NEW.TransferId)
 THEN RAISE(ABORT,'Transfer allocations exceed transfer amount') END;
 SELECT CASE WHEN NOT EXISTS(
  SELECT 1 FROM Transfers t JOIN Distributions d ON d.DistributionId=NEW.DistributionId
  JOIN PaymentAllocations pa ON pa.AllocationId=d.AllocationId JOIN Payments p ON p.PaymentId=pa.PaymentId
  WHERE t.TransferId=NEW.TransferId AND p.ReceivedBy<>t.ToParty AND
   ((p.ReceivedBy='Partner' AND t.FromParty='Partner' AND t.ToParty='User') OR
    (p.ReceivedBy='User' AND t.FromParty='User' AND t.ToParty='Partner'))
 ) THEN RAISE(ABORT,'Transfer direction does not match distribution') END;
END;
CREATE TRIGGER IF NOT EXISTS TR_Transfer_NoUpdate BEFORE UPDATE ON Transfers BEGIN SELECT RAISE(ABORT,'Transfers are immutable; use correction'); END;
CREATE TRIGGER IF NOT EXISTS TR_Transfer_NoDelete BEFORE DELETE ON Transfers BEGIN SELECT RAISE(ABORT,'Transfers cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_TransferAllocation_NoUpdate BEFORE UPDATE ON TransferAllocations BEGIN SELECT RAISE(ABORT,'Transfer allocations are immutable'); END;
CREATE TRIGGER IF NOT EXISTS TR_TransferAllocation_NoDelete BEFORE DELETE ON TransferAllocations BEGIN SELECT RAISE(ABORT,'Transfer allocations cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS TR_FinancialTerms_NoOverlap_Insert BEFORE INSERT ON FinancialTerms BEGIN
 SELECT CASE WHEN EXISTS(SELECT 1 FROM FinancialTerms f WHERE
  ((NEW.CaseId IS NOT NULL AND f.CaseId=NEW.CaseId) OR (NEW.AssignmentId IS NOT NULL AND f.AssignmentId=NEW.AssignmentId))
  AND COALESCE(f.ValidTo,'9999-12-31')>=NEW.ValidFrom AND COALESCE(NEW.ValidTo,'9999-12-31')>=f.ValidFrom)
 THEN RAISE(ABORT,'Financial terms periods overlap') END;
END;
CREATE TRIGGER IF NOT EXISTS TR_DeadlineHistory_Required AFTER UPDATE OF DueDate ON Deadlines
WHEN OLD.DueDate<>NEW.DueDate BEGIN
 INSERT INTO DeadlineHistory(DeadlineId,OldDueDate,NewDueDate,ChangeDate,ChangeReason)
 VALUES(NEW.DeadlineId,OLD.DueDate,NEW.DueDate,datetime('now'),'Changed in application');
END;
