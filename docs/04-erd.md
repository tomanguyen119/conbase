# CONBASE – ERD

> Tự sinh từ mô hình dữ liệu. Cột audit chuẩn (TenantId, CreatedAt, …) được lược bỏ để dễ đọc.

## 1. Bản đồ phụ thuộc giữa các module (số khóa ngoại liên module)

```mermaid
flowchart LR
  core["M01 core"]
  wf["M17 wf"]
  doc["M16 doc"]
  crm["M02 crm"]
  prj["M06 prj"]
  est["M03b est"]
  tnd["M03 tnd"]
  mat["M08 mat"]
  sup["M04 sup"]
  sub["M05 sub"]
  pur["M09 pur"]
  ctr["M07 ctr"]
  inv["M10 inv"]
  ops["M11 ops"]
  acp["M12 acp"]
  eqp["M15 eqp"]
  fin["M13 fin"]
  pay["M14 pay"]
  rpt["M18 rpt"]
  ai["AI ai"]
  core -->|2| prj
  core -->|1| ctr
  wf -->|11| core
  wf -->|2| prj
  doc -->|2| prj
  doc -->|5| core
  crm -->|9| core
  crm -->|1| prj
  crm -->|1| doc
  prj -->|10| core
  prj -->|1| crm
  est -->|3| prj
  est -->|2| tnd
  est -->|1| core
  est -->|4| mat
  est -->|1| wf
  tnd -->|1| prj
  tnd -->|1| crm
  tnd -->|4| core
  tnd -->|1| est
  tnd -->|1| wf
  mat -->|9| core
  mat -->|1| doc
  mat -->|2| pur
  mat -->|1| prj
  sup -->|9| core
  sup -->|1| doc
  sup -->|1| mat
  sub -->|1| prj
  sub -->|2| core
  sub -->|3| ctr
  sub -->|1| est
  pur -->|4| prj
  pur -->|8| mat
  pur -->|6| est
  pur -->|13| core
  pur -->|3| wf
  pur -->|1| sub
  pur -->|1| ctr
  pur -->|1| inv
  ctr -->|3| prj
  ctr -->|3| core
  ctr -->|3| est
  ctr -->|1| sub
  ctr -->|1| pur
  ctr -->|2| tnd
  ctr -->|4| wf
  ctr -->|2| doc
  ctr -->|1| mat
  inv -->|4| prj
  inv -->|7| core
  inv -->|8| mat
  inv -->|3| pur
  inv -->|2| est
  ops -->|10| prj
  ops -->|9| core
  ops -->|1| est
  ops -->|1| ctr
  ops -->|1| inv
  ops -->|1| doc
  acp -->|4| prj
  acp -->|5| ctr
  acp -->|1| core
  acp -->|1| ops
  acp -->|3| wf
  acp -->|1| est
  eqp -->|5| core
  eqp -->|5| prj
  fin -->|10| prj
  fin -->|4| est
  fin -->|1| wf
  fin -->|10| core
  fin -->|5| ctr
  fin -->|1| pur
  fin -->|4| acp
  pay -->|7| core
  pay -->|3| fin
  pay -->|1| wf
  pay -->|1| prj
  pay -->|1| ctr
  rpt -->|4| core
  ai -->|4| core
```

## 2. M01 – Quản trị hệ thống & Master Data dùng chung

```mermaid
erDiagram
  core_Tenant {
    bigint Id PK
    code TenantCode
    name TenantName
    str20 TaxCode
    enum Status
    dt CreatedAt
  }
  core_Currency {
    bigint Id PK
    str3 CurrencyCode
    str100 CurrencyName
    smallint DecimalPlaces
  }
  core_Country {
    bigint Id PK
    str2 CountryCode
    str100 CountryName
  }
  core_Company {
    bigint Id PK
    code CompanyCode
    name CompanyName
    str100 ShortName
    str20 TaxCode
    str500 Address
    str30 Phone
    str255 Email
    id ParentCompanyId FK
    id BaseCurrencyId FK
    enum Status
  }
  core_Branch {
    bigint Id PK
    code BranchCode
    name BranchName
    str500 Address
    enum Status
  }
  core_Department {
    bigint Id PK
    code DepartmentCode
    name DepartmentName
    id ParentDepartmentId FK
    id BranchId FK
    id HeadUserId FK
    str100 HrOnlineRef
    enum Status
  }
  core_Partner {
    bigint Id PK
    code PartnerCode
    name PartnerName
    str100 ShortName
    enum PartnerType
    str20 TaxCode
    str500 Address
    id CountryId FK
    str30 Phone
    str255 Email
    str255 Website
    str150 LegalRepresentative
    bit IsCustomer
    bit IsInvestor
    bit IsSupplier
    bit IsSubcontractor
    bit IsCompetitor
    id SourceId FK
    text Note
    enum Status
  }
  core_PartnerContact {
    bigint Id PK
    id PartnerId FK
    str150 FullName
    str100 Position
    str30 Phone
    str255 Email
    bit IsPrimary
    bit IsActive
  }
  core_PartnerBankAccount {
    bigint Id PK
    id PartnerId FK
    str150 BankName
    str150 BankBranch
    str50 AccountNo
    str150 AccountName
    bit IsDefault
    bit IsActive
  }
  core_PartnerEvaluation {
    bigint Id PK
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    date EvaluationDate
    dec QualityScore
    dec ScheduleScore
    dec FinancialScore
    dec SafetyScore
    dec ServiceScore
    dec OverallScore
    text Comment
    id EvaluatorUserId FK
  }
  core_AppUser {
    bigint Id PK
    str100 UserName
    str255 Email
    str255 NormalizedEmail
    str500 PasswordHash
    str150 FullName
    str30 Phone
    enum UserType
    id PartnerId FK
    id DefaultCompanyId FK
    id DepartmentId FK
    str100 HrOnlineEmployeeRef
    bit IsTenantAdmin
    bit IsLocked
    int FailedLoginCount
    dt LockoutEndAt
    dt LastLoginAt
    bit MustChangePassword
    guid SecurityStamp
    enum Status
  }
  core_UserCompany {
    bigint Id PK
    id UserId FK
    id CompanyId FK
    bit IsDefault
  }
  core_Role {
    bigint Id PK
    code RoleCode
    name RoleName
    str500 Description
    bit IsSystem
  }
  core_Permission {
    bigint Id PK
    str150 PermissionCode
    code ModuleCode
    code FeatureCode
    code ActionCode
    str500 Description
  }
  core_RolePermission {
    bigint Id PK
    id RoleId FK
    id PermissionId FK
  }
  core_UserGroup {
    bigint Id PK
    code GroupCode
    name GroupName
    str500 Description
  }
  core_UserGroupMember {
    bigint Id PK
    id GroupId FK
    id UserId FK
  }
  core_RoleAssignment {
    bigint Id PK
    id UserId FK
    id GroupId FK
    id RoleId FK
    enum ScopeType
    id CompanyId FK
    id BranchId FK
    id DepartmentId FK
    id ProjectId FK
    date ValidFrom
    date ValidTo
  }
  core_RefreshToken {
    bigint Id PK
    id UserId FK
    str128 TokenHash
    guid FamilyId
    dt ExpiresAt
    str64 CreatedByIp
    dt RevokedAt
    str100 RevokedReason
    id ReplacedByTokenId FK
  }
  core_LoginLog {
    bigint Id PK
    id UserId FK
    str255 UserName
    bit IsSuccess
    str100 FailureReason
    str64 IpAddress
    str500 UserAgent
  }
  core_AuditLog {
    bigint Id PK
    id CompanyId
    id UserId FK
    str50 Action
    str100 EntityName
    id EntityId
    text BeforeJson
    text AfterJson
    str64 IpAddress
    str64 CorrelationId
  }
  core_LookupType {
    bigint Id PK
    code TypeCode
    name TypeName
    bit IsSystem
  }
  core_LookupValue {
    bigint Id PK
    id TenantId FK
    id LookupTypeId FK
    code ValueCode
    name ValueName
    int SortOrder
    bit IsActive
  }
  core_Setting {
    bigint Id PK
    id CompanyId FK
    str150 SettingKey
    text SettingValue
  }
  core_NumberSequence {
    bigint Id PK
    id CompanyId FK
    code SequenceCode
    str10 PeriodKey
    str20 Prefix
    smallint Padding
    id CurrentValue
  }
  core_FiscalPeriod {
    bigint Id PK
    str10 PeriodCode
    date StartDate
    date EndDate
    bit IsClosed
    dt ClosedAt
    id ClosedBy FK
  }
  core_Notification {
    bigint Id PK
    id UserId FK
    str50 Category
    str255 Title
    str2000 Body
    str100 EntityName
    id EntityId
    bit IsRead
    dt ReadAt
  }
  core_NotificationTemplate {
    bigint Id PK
    code TemplateCode
    enum Channel
    str255 Subject
    text Body
  }
  core_OutboxMessage {
    bigint Id PK
    enum Channel
    str255 Recipient
    str255 Subject
    text Body
    enum Status
    int Attempts
    dt NextAttemptAt
    dt SentAt
    str2000 LastError
  }
  core_IntegrationEndpoint {
    bigint Id PK
    code EndpointCode
    name EndpointName
    enum SystemType
    str500 BaseUrl
    enum AuthType
    str2000 SecretEncrypted
    bit IsActive
  }
  core_ApiClient {
    bigint Id PK
    str100 ClientId
    name ClientName
    str500 ClientSecretHash
    str2000 Scopes
    bit IsActive
  }
  core_Company ||--o{ core_Company : "ParentCompanyId"
  core_Currency ||--o{ core_Company : "BaseCurrencyId"
  core_Department ||--o{ core_Department : "ParentDepartmentId"
  core_Branch ||--o{ core_Department : "BranchId"
  core_AppUser ||--o{ core_Department : "HeadUserId"
  core_Country ||--o{ core_Partner : "CountryId"
  core_LookupValue ||--o{ core_Partner : "SourceId"
  core_Partner ||--o{ core_PartnerContact : "PartnerId"
  core_Partner ||--o{ core_PartnerBankAccount : "PartnerId"
  core_Partner ||--o{ core_PartnerEvaluation : "PartnerId"
  prj_Project ||--o{ core_PartnerEvaluation : "ProjectId"
  ctr_Contract ||--o{ core_PartnerEvaluation : "ContractId"
  core_AppUser ||--o{ core_PartnerEvaluation : "EvaluatorUserId"
  core_Partner ||--o{ core_AppUser : "PartnerId"
  core_Company ||--o{ core_AppUser : "DefaultCompanyId"
  core_Department ||--o{ core_AppUser : "DepartmentId"
  core_AppUser ||--o{ core_UserCompany : "UserId"
  core_Company ||--o{ core_UserCompany : "CompanyId"
  core_Role ||--o{ core_RolePermission : "RoleId"
  core_Permission ||--o{ core_RolePermission : "PermissionId"
  core_UserGroup ||--o{ core_UserGroupMember : "GroupId"
  core_AppUser ||--o{ core_UserGroupMember : "UserId"
  core_AppUser ||--o{ core_RoleAssignment : "UserId"
  core_UserGroup ||--o{ core_RoleAssignment : "GroupId"
  core_Role ||--o{ core_RoleAssignment : "RoleId"
  core_Company ||--o{ core_RoleAssignment : "CompanyId"
  core_Branch ||--o{ core_RoleAssignment : "BranchId"
  core_Department ||--o{ core_RoleAssignment : "DepartmentId"
  prj_Project ||--o{ core_RoleAssignment : "ProjectId"
  core_AppUser ||--o{ core_RefreshToken : "UserId"
  core_RefreshToken ||--o{ core_RefreshToken : "ReplacedByTokenId"
  core_AppUser ||--o{ core_LoginLog : "UserId"
  core_AppUser ||--o{ core_AuditLog : "UserId"
  core_Tenant ||--o{ core_LookupValue : "TenantId"
  core_LookupType ||--o{ core_LookupValue : "LookupTypeId"
  core_Company ||--o{ core_Setting : "CompanyId"
  core_Company ||--o{ core_NumberSequence : "CompanyId"
  core_AppUser ||--o{ core_FiscalPeriod : "ClosedBy"
  core_AppUser ||--o{ core_Notification : "UserId"
```

## 3. M17 – Workflow & Phê duyệt

```mermaid
erDiagram
  wf_WorkflowDefinition {
    bigint Id PK
    code WorkflowCode
    name WorkflowName
    code DocumentType
    id CompanyId FK
    id BranchId FK
    id ProjectId FK
    money MinAmount
    money MaxAmount
    int Priority
    int VersionNo
    bit IsActive
  }
  wf_WorkflowStep {
    bigint Id PK
    id DefinitionId FK
    int StepNo
    name StepName
    enum ApprovalMode
    enum ApproverType
    id ApproverRoleId FK
    id ApproverUserId FK
    money MinAmount
    int SlaHours
    bit AllowDelegate
    id EscalateToRoleId FK
  }
  wf_WorkflowInstance {
    bigint Id PK
    id DefinitionId FK
    code DocumentType
    id DocumentId
    str50 DocumentNo
    str255 Title
    money Amount
    id ProjectId FK
    int CurrentStepNo
    id SubmittedBy FK
    dt SubmittedAt
    dt CompletedAt
    enum Status
  }
  wf_WorkflowTask {
    bigint Id PK
    id InstanceId FK
    id StepId FK
    int StepNo
    id AssigneeUserId FK
    id DelegatedFromUserId FK
    dt DueAt
    dt ActedAt
    str2000 Comment
    int ReminderCount
    enum Status
  }
  wf_WorkflowHistory {
    bigint Id PK
    id InstanceId FK
    id TaskId FK
    enum Action
    id ActorUserId FK
    str2000 Comment
  }
  wf_ApprovalDelegation {
    bigint Id PK
    id FromUserId FK
    id ToUserId FK
    code DocumentType
    date StartDate
    date EndDate
    bit IsActive
  }
  core_Company ||--o{ wf_WorkflowDefinition : "CompanyId"
  core_Branch ||--o{ wf_WorkflowDefinition : "BranchId"
  prj_Project ||--o{ wf_WorkflowDefinition : "ProjectId"
  wf_WorkflowDefinition ||--o{ wf_WorkflowStep : "DefinitionId"
  core_Role ||--o{ wf_WorkflowStep : "ApproverRoleId"
  core_AppUser ||--o{ wf_WorkflowStep : "ApproverUserId"
  core_Role ||--o{ wf_WorkflowStep : "EscalateToRoleId"
  wf_WorkflowDefinition ||--o{ wf_WorkflowInstance : "DefinitionId"
  prj_Project ||--o{ wf_WorkflowInstance : "ProjectId"
  core_AppUser ||--o{ wf_WorkflowInstance : "SubmittedBy"
  wf_WorkflowInstance ||--o{ wf_WorkflowTask : "InstanceId"
  wf_WorkflowStep ||--o{ wf_WorkflowTask : "StepId"
  core_AppUser ||--o{ wf_WorkflowTask : "AssigneeUserId"
  core_AppUser ||--o{ wf_WorkflowTask : "DelegatedFromUserId"
  wf_WorkflowInstance ||--o{ wf_WorkflowHistory : "InstanceId"
  wf_WorkflowTask ||--o{ wf_WorkflowHistory : "TaskId"
  core_AppUser ||--o{ wf_WorkflowHistory : "ActorUserId"
  core_AppUser ||--o{ wf_ApprovalDelegation : "FromUserId"
  core_AppUser ||--o{ wf_ApprovalDelegation : "ToUserId"
```

## 4. M16 – Quản lý tài liệu

```mermaid
erDiagram
  doc_Folder {
    bigint Id PK
    id ParentFolderId FK
    name FolderName
    id ProjectId FK
  }
  doc_Document {
    bigint Id PK
    str50 DocumentNo
    str255 Title
    enum Category
    id FolderId FK
    id ProjectId FK
    id PartnerId FK
    int CurrentVersionNo
    enum Confidentiality
    str500 Tags
    str2000 Description
    enum Status
  }
  doc_DocumentVersion {
    bigint Id PK
    id DocumentId FK
    int VersionNo
    str255 FileName
    str100 ContentType
    id FileSize
    str500 StorageKey
    str64 Sha256
    str500 ChangeNote
    id CreatedBy FK
  }
  doc_DocumentLink {
    bigint Id PK
    id DocumentId FK
    str100 EntityName
    id EntityId
    str50 Purpose
    id CreatedBy FK
  }
  doc_DocumentAccess {
    bigint Id PK
    id DocumentId FK
    id UserId FK
    id RoleId FK
    enum AccessLevel
  }
  doc_Folder ||--o{ doc_Folder : "ParentFolderId"
  prj_Project ||--o{ doc_Folder : "ProjectId"
  doc_Folder ||--o{ doc_Document : "FolderId"
  prj_Project ||--o{ doc_Document : "ProjectId"
  core_Partner ||--o{ doc_Document : "PartnerId"
  doc_Document ||--o{ doc_DocumentVersion : "DocumentId"
  core_AppUser ||--o{ doc_DocumentVersion : "CreatedBy"
  doc_Document ||--o{ doc_DocumentLink : "DocumentId"
  core_AppUser ||--o{ doc_DocumentLink : "CreatedBy"
  doc_Document ||--o{ doc_DocumentAccess : "DocumentId"
  core_AppUser ||--o{ doc_DocumentAccess : "UserId"
  core_Role ||--o{ doc_DocumentAccess : "RoleId"
```

## 5. M02 – CRM & Cơ hội kinh doanh

```mermaid
erDiagram
  crm_Opportunity {
    bigint Id PK
    code OpportunityCode
    name OpportunityName
    id CustomerPartnerId FK
    id InvestorPartnerId FK
    id ContactId FK
    id SourceId FK
    id ProjectTypeId FK
    str255 Location
    money EstimatedValue
    pct WinProbability
    date ExpectedAwardDate
    id OwnerUserId FK
    enum Stage
    str1000 LostReason
    id ConvertedProjectId FK
    text Description
  }
  crm_Activity {
    bigint Id PK
    enum ActivityType
    str255 Subject
    text Description
    id PartnerId FK
    id ContactId FK
    id OpportunityId FK
    dt ScheduledAt
    dt CompletedAt
    id OwnerUserId FK
    str1000 Outcome
    enum Status
  }
  crm_CapabilityProfile {
    bigint Id PK
    name ProfileName
    text Description
    date ValidUntil
    id DocumentId FK
    enum Status
  }
  core_Partner ||--o{ crm_Opportunity : "CustomerPartnerId"
  core_Partner ||--o{ crm_Opportunity : "InvestorPartnerId"
  core_PartnerContact ||--o{ crm_Opportunity : "ContactId"
  core_LookupValue ||--o{ crm_Opportunity : "SourceId"
  core_LookupValue ||--o{ crm_Opportunity : "ProjectTypeId"
  core_AppUser ||--o{ crm_Opportunity : "OwnerUserId"
  prj_Project ||--o{ crm_Opportunity : "ConvertedProjectId"
  core_Partner ||--o{ crm_Activity : "PartnerId"
  core_PartnerContact ||--o{ crm_Activity : "ContactId"
  crm_Opportunity ||--o{ crm_Activity : "OpportunityId"
  core_AppUser ||--o{ crm_Activity : "OwnerUserId"
  doc_Document ||--o{ crm_CapabilityProfile : "DocumentId"
```

## 6. M06 – Quản lý dự án (trung tâm liên kết dữ liệu)

```mermaid
erDiagram
  prj_Project {
    bigint Id PK
    code ProjectCode
    name ProjectName
    id InvestorPartnerId FK
    id MainContractorPartnerId FK
    id ProjectTypeId FK
    id BranchId FK
    id OpportunityId FK
    str500 Location
    money ContractValue
    money BudgetAmount
    id CurrencyId FK
    date StartDate
    date PlannedEndDate
    date ActualEndDate
    id ProjectManagerUserId FK
    pct ProgressPercent
    text Description
    enum Status
  }
  prj_ProjectMember {
    bigint Id PK
    id ProjectId FK
    id UserId FK
    enum ProjectRole
    str100 HrOnlineEmployeeRef
    date FromDate
    date ToDate
    bit IsActive
  }
  prj_Phase {
    bigint Id PK
    id ProjectId FK
    code PhaseCode
    name PhaseName
    int SortOrder
    date PlannedStart
    date PlannedEnd
    date ActualStart
    date ActualEnd
    enum Status
  }
  prj_WbsItem {
    bigint Id PK
    id ProjectId FK
    id ParentId FK
    id PhaseId FK
    str50 WbsCode
    name WbsName
    smallint Level
    int SortOrder
    date PlannedStart
    date PlannedEnd
    date ActualStart
    date ActualEnd
    pct Weight
    pct ProgressPercent
    id ResponsibleUserId FK
    bit IsMilestone
  }
  prj_WbsDependency {
    bigint Id PK
    id PredecessorId FK
    id SuccessorId FK
    enum DependencyType
    int LagDays
  }
  prj_Milestone {
    bigint Id PK
    id ProjectId FK
    id WbsItemId FK
    name MilestoneName
    enum MilestoneType
    date PlannedDate
    date ActualDate
    enum Status
  }
  prj_ProjectTask {
    bigint Id PK
    id ProjectId FK
    id WbsItemId FK
    str255 Title
    text Description
    id AssigneeUserId FK
    date DueDate
    enum Priority
    dt CompletedAt
    enum Status
  }
  prj_Risk {
    bigint Id PK
    id ProjectId FK
    code RiskCode
    str255 Title
    enum Category
    smallint Probability
    smallint Impact
    text MitigationPlan
    id OwnerUserId FK
    enum Status
  }
  core_Partner ||--o{ prj_Project : "InvestorPartnerId"
  core_Partner ||--o{ prj_Project : "MainContractorPartnerId"
  core_LookupValue ||--o{ prj_Project : "ProjectTypeId"
  core_Branch ||--o{ prj_Project : "BranchId"
  crm_Opportunity ||--o{ prj_Project : "OpportunityId"
  core_Currency ||--o{ prj_Project : "CurrencyId"
  core_AppUser ||--o{ prj_Project : "ProjectManagerUserId"
  prj_Project ||--o{ prj_ProjectMember : "ProjectId"
  core_AppUser ||--o{ prj_ProjectMember : "UserId"
  prj_Project ||--o{ prj_Phase : "ProjectId"
  prj_Project ||--o{ prj_WbsItem : "ProjectId"
  prj_WbsItem ||--o{ prj_WbsItem : "ParentId"
  prj_Phase ||--o{ prj_WbsItem : "PhaseId"
  core_AppUser ||--o{ prj_WbsItem : "ResponsibleUserId"
  prj_WbsItem ||--o{ prj_WbsDependency : "PredecessorId"
  prj_WbsItem ||--o{ prj_WbsDependency : "SuccessorId"
  prj_Project ||--o{ prj_Milestone : "ProjectId"
  prj_WbsItem ||--o{ prj_Milestone : "WbsItemId"
  prj_Project ||--o{ prj_ProjectTask : "ProjectId"
  prj_WbsItem ||--o{ prj_ProjectTask : "WbsItemId"
  core_AppUser ||--o{ prj_ProjectTask : "AssigneeUserId"
  prj_Project ||--o{ prj_Risk : "ProjectId"
  core_AppUser ||--o{ prj_Risk : "OwnerUserId"
```

## 7. M03b – BOQ, Dự toán & Mã chi phí (dùng chung)

```mermaid
erDiagram
  est_CostCode {
    bigint Id PK
    code CostCode
    name CostName
    id ParentId FK
    enum CostElement
    bit IsActive
  }
  est_Boq {
    bigint Id PK
    str50 BoqNo
    name BoqName
    enum BoqType
    id ProjectId FK
    id TenderPackageId FK
    id SourceBoqId FK
    int VersionNo
    id CurrencyId FK
    money TotalAmount
    bit IsLocked
    enum Status
  }
  est_BoqItem {
    bigint Id PK
    id BoqId FK
    id ParentItemId FK
    str50 ItemNo
    enum ItemType
    str1000 Description
    str2000 Specification
    id UomId FK
    qty Quantity
    money UnitPrice
    id MaterialId FK
    id WbsItemId FK
    id CostCodeId FK
    id SourceItemId FK
    int SortOrder
  }
  est_Estimate {
    bigint Id PK
    str50 EstimateNo
    enum EstimateType
    id ProjectId FK
    id TenderPackageId FK
    id BoqId FK
    int VersionNo
    money DirectCost
    pct OverheadPct
    pct ProfitPct
    pct VatPct
    money TotalAmount
    id WorkflowInstanceId FK
    dt ApprovedAt
    enum Status
  }
  est_EstimateLine {
    bigint Id PK
    id EstimateId FK
    id BoqItemId FK
    enum CostElement
    id MaterialId FK
    id CostCodeId FK
    str1000 Description
    id UomId FK
    qty NormQuantity
    qty Quantity
    money UnitCost
  }
  est_CostCode ||--o{ est_CostCode : "ParentId"
  prj_Project ||--o{ est_Boq : "ProjectId"
  tnd_TenderPackage ||--o{ est_Boq : "TenderPackageId"
  est_Boq ||--o{ est_Boq : "SourceBoqId"
  core_Currency ||--o{ est_Boq : "CurrencyId"
  est_Boq ||--o{ est_BoqItem : "BoqId"
  est_BoqItem ||--o{ est_BoqItem : "ParentItemId"
  mat_Uom ||--o{ est_BoqItem : "UomId"
  mat_Material ||--o{ est_BoqItem : "MaterialId"
  prj_WbsItem ||--o{ est_BoqItem : "WbsItemId"
  est_CostCode ||--o{ est_BoqItem : "CostCodeId"
  est_BoqItem ||--o{ est_BoqItem : "SourceItemId"
  prj_Project ||--o{ est_Estimate : "ProjectId"
  tnd_TenderPackage ||--o{ est_Estimate : "TenderPackageId"
  est_Boq ||--o{ est_Estimate : "BoqId"
  wf_WorkflowInstance ||--o{ est_Estimate : "WorkflowInstanceId"
  est_Estimate ||--o{ est_EstimateLine : "EstimateId"
  est_BoqItem ||--o{ est_EstimateLine : "BoqItemId"
  mat_Material ||--o{ est_EstimateLine : "MaterialId"
  est_CostCode ||--o{ est_EstimateLine : "CostCodeId"
  mat_Uom ||--o{ est_EstimateLine : "UomId"
```

## 8. M03 – Quản lý đấu thầu (dự thầu với chủ đầu tư)

```mermaid
erDiagram
  tnd_TenderPackage {
    bigint Id PK
    code PackageCode
    name PackageName
    id ProjectId FK
    id OpportunityId FK
    id InvestorPartnerId FK
    money EstimatedValue
    money PlannedBudget
    money BidSecurityAmount
    date IssueDate
    dt SubmissionDeadline
    dt OpeningDate
    id OwnerUserId FK
    enum ContractType
    money BidPrice
    dt BidPriceApprovedAt
    date ResultDate
    str2000 ResultNote
    enum Status
  }
  tnd_TenderTask {
    bigint Id PK
    id TenderPackageId FK
    str255 Title
    id AssigneeUserId FK
    date DueDate
    dt DoneAt
    enum Status
  }
  tnd_PriceRevision {
    bigint Id PK
    id TenderPackageId FK
    int RevisionNo
    id EstimateId FK
    money BidPrice
    pct DiscountPct
    str2000 Reason
    id WorkflowInstanceId FK
    enum Status
  }
  tnd_Competitor {
    bigint Id PK
    id TenderPackageId FK
    id PartnerId FK
    name CompetitorName
    money BidPrice
    dec TechnicalScore
    int Rank
    bit IsWinner
    str1000 Note
  }
  prj_Project ||--o{ tnd_TenderPackage : "ProjectId"
  crm_Opportunity ||--o{ tnd_TenderPackage : "OpportunityId"
  core_Partner ||--o{ tnd_TenderPackage : "InvestorPartnerId"
  core_AppUser ||--o{ tnd_TenderPackage : "OwnerUserId"
  tnd_TenderPackage ||--o{ tnd_TenderTask : "TenderPackageId"
  core_AppUser ||--o{ tnd_TenderTask : "AssigneeUserId"
  tnd_TenderPackage ||--o{ tnd_PriceRevision : "TenderPackageId"
  est_Estimate ||--o{ tnd_PriceRevision : "EstimateId"
  wf_WorkflowInstance ||--o{ tnd_PriceRevision : "WorkflowInstanceId"
  tnd_TenderPackage ||--o{ tnd_Competitor : "TenderPackageId"
  core_Partner ||--o{ tnd_Competitor : "PartnerId"
```

## 9. M08 – Danh mục vật tư chuẩn hóa

```mermaid
erDiagram
  mat_Uom {
    bigint Id PK
    id TenantId FK
    str20 UomCode
    str100 UomName
    enum UomType
  }
  mat_UomConversion {
    bigint Id PK
    id MaterialId FK
    id FromUomId FK
    id ToUomId FK
    qty Factor
  }
  mat_Category {
    bigint Id PK
    code CategoryCode
    name CategoryName
    str255 EnglishName
    int SortOrder
  }
  mat_MaterialGroup {
    bigint Id PK
    id CategoryId FK
    code GroupCode
    name GroupName
    str255 EnglishName
  }
  mat_Brand {
    bigint Id PK
    str150 BrandName
    id ManufacturerId FK
  }
  mat_Manufacturer {
    bigint Id PK
    str150 ManufacturerName
    id CountryId FK
    id PartnerId FK
    str255 Website
  }
  mat_Material {
    bigint Id PK
    str50 MaterialCode
    str255 MaterialName
    str255 EnglishName
    id CategoryId FK
    id GroupId FK
    str1000 Specification
    id BrandId FK
    id ManufacturerId FK
    id OriginCountryId FK
    id BaseUomId FK
    str2000 StandardDescription
    text TechnicalSpecification
    bit IsStockItem
    bit TrackLot
    bit TrackSerial
    str450 NormalizedKey
    enum Status
  }
  mat_ClassificationSystem {
    bigint Id PK
    code SystemCode
    name SystemName
    str50 Edition
    str255 Publisher
  }
  mat_MaterialCode {
    bigint Id PK
    id MaterialId FK
    enum CodeType
    str100 Code
    id CompanyId FK
    id PartnerId FK
    id ManufacturerId FK
    id ClassificationSystemId FK
    bit IsVerified
    id VerifiedBy FK
    dt VerifiedAt
    str500 Note
  }
  mat_Certificate {
    bigint Id PK
    id MaterialId FK
    enum CertType
    str100 CertNo
    str255 IssuedBy
    date IssueDate
    date ExpiryDate
    id DocumentId FK
  }
  mat_PriceHistory {
    bigint Id PK
    id MaterialId FK
    id PartnerId FK
    id UomId FK
    money UnitPrice
    id CurrencyId FK
    date PriceDate
    enum SourceType
    id QuotationLineId FK
    id PoLineId FK
    id ProjectId FK
  }
  core_Tenant ||--o{ mat_Uom : "TenantId"
  mat_Material ||--o{ mat_UomConversion : "MaterialId"
  mat_Uom ||--o{ mat_UomConversion : "FromUomId"
  mat_Uom ||--o{ mat_UomConversion : "ToUomId"
  mat_Category ||--o{ mat_MaterialGroup : "CategoryId"
  mat_Manufacturer ||--o{ mat_Brand : "ManufacturerId"
  core_Country ||--o{ mat_Manufacturer : "CountryId"
  core_Partner ||--o{ mat_Manufacturer : "PartnerId"
  mat_Category ||--o{ mat_Material : "CategoryId"
  mat_MaterialGroup ||--o{ mat_Material : "GroupId"
  mat_Brand ||--o{ mat_Material : "BrandId"
  mat_Manufacturer ||--o{ mat_Material : "ManufacturerId"
  core_Country ||--o{ mat_Material : "OriginCountryId"
  mat_Uom ||--o{ mat_Material : "BaseUomId"
  mat_Material ||--o{ mat_MaterialCode : "MaterialId"
  core_Company ||--o{ mat_MaterialCode : "CompanyId"
  core_Partner ||--o{ mat_MaterialCode : "PartnerId"
  mat_Manufacturer ||--o{ mat_MaterialCode : "ManufacturerId"
  mat_ClassificationSystem ||--o{ mat_MaterialCode : "ClassificationSystemId"
  core_AppUser ||--o{ mat_MaterialCode : "VerifiedBy"
  mat_Material ||--o{ mat_Certificate : "MaterialId"
  doc_Document ||--o{ mat_Certificate : "DocumentId"
  mat_Material ||--o{ mat_PriceHistory : "MaterialId"
  core_Partner ||--o{ mat_PriceHistory : "PartnerId"
  mat_Uom ||--o{ mat_PriceHistory : "UomId"
  core_Currency ||--o{ mat_PriceHistory : "CurrencyId"
  pur_QuotationLine ||--o{ mat_PriceHistory : "QuotationLineId"
  pur_PurchaseOrderLine ||--o{ mat_PriceHistory : "PoLineId"
  prj_Project ||--o{ mat_PriceHistory : "ProjectId"
```

## 10. M04 – Cổng nhà cung cấp & hồ sơ nhà cung ứng

```mermaid
erDiagram
  sup_VendorRegistration {
    bigint Id PK
    str50 RegistrationNo
    name CompanyName
    str20 TaxCode
    str255 Email
    str30 Phone
    str500 Address
    enum VendorType
    text Description
    id ReviewedBy FK
    dt ReviewedAt
    id PartnerId FK
    enum Status
  }
  sup_VendorProfile {
    bigint Id PK
    id PartnerId FK
    smallint EstablishedYear
    money CharterCapital
    int EmployeeCount
    text SupplyCapacity
    str1000 ServiceAreas
    str2000 Certifications
    enum ApprovalStatus
    id ApprovedBy FK
    dt ApprovedAt
  }
  sup_VendorLegalDocument {
    bigint Id PK
    id PartnerId FK
    enum DocType
    str100 DocNo
    date IssueDate
    date ExpiryDate
    id DocumentId FK
    id VerifiedBy FK
    dt VerifiedAt
  }
  sup_VendorMaterial {
    bigint Id PK
    id PartnerId FK
    id MaterialId FK
    str100 VendorMaterialCode
    int LeadTimeDays
    qty MinOrderQty
    bit IsActive
  }
  sup_VendorTrade {
    bigint Id PK
    id PartnerId FK
    id TradeId FK
    int ExperienceYears
    money MaxContractValue
  }
  core_AppUser ||--o{ sup_VendorRegistration : "ReviewedBy"
  core_Partner ||--o{ sup_VendorRegistration : "PartnerId"
  core_Partner ||--o{ sup_VendorProfile : "PartnerId"
  core_AppUser ||--o{ sup_VendorProfile : "ApprovedBy"
  core_Partner ||--o{ sup_VendorLegalDocument : "PartnerId"
  doc_Document ||--o{ sup_VendorLegalDocument : "DocumentId"
  core_AppUser ||--o{ sup_VendorLegalDocument : "VerifiedBy"
  core_Partner ||--o{ sup_VendorMaterial : "PartnerId"
  mat_Material ||--o{ sup_VendorMaterial : "MaterialId"
  core_Partner ||--o{ sup_VendorTrade : "PartnerId"
  core_LookupValue ||--o{ sup_VendorTrade : "TradeId"
```

## 11. M05 – Quản lý thầu phụ

```mermaid
erDiagram
  sub_WorkPackage {
    bigint Id PK
    id ProjectId FK
    code PackageCode
    name PackageName
    id TradeId FK
    text ScopeOfWork
    money BudgetAmount
    date PlannedStart
    date PlannedEnd
    id ContractId FK
    enum Status
  }
  sub_WorkPackageItem {
    bigint Id PK
    id WorkPackageId FK
    id BoqItemId FK
    qty Quantity
    str500 Note
  }
  sub_Violation {
    bigint Id PK
    id ContractId FK
    id PartnerId FK
    date ViolationDate
    enum ViolationType
    text Description
    money PenaltyAmount
    enum Status
  }
  sub_WarrantyClaim {
    bigint Id PK
    id ContractId FK
    date ClaimDate
    text Description
    date DueDate
    dt ResolvedAt
    money CostAmount
    enum Status
  }
  prj_Project ||--o{ sub_WorkPackage : "ProjectId"
  core_LookupValue ||--o{ sub_WorkPackage : "TradeId"
  ctr_Contract ||--o{ sub_WorkPackage : "ContractId"
  sub_WorkPackage ||--o{ sub_WorkPackageItem : "WorkPackageId"
  est_BoqItem ||--o{ sub_WorkPackageItem : "BoqItemId"
  ctr_Contract ||--o{ sub_Violation : "ContractId"
  core_Partner ||--o{ sub_Violation : "PartnerId"
  ctr_Contract ||--o{ sub_WarrantyClaim : "ContractId"
```

## 12. M09 – Mua hàng & Phiên báo giá (dùng chung NCC và thầu phụ)

```mermaid
erDiagram
  pur_PurchasePlan {
    bigint Id PK
    str50 PlanNo
    id ProjectId FK
    date PeriodFrom
    date PeriodTo
    enum Status
  }
  pur_PurchasePlanLine {
    bigint Id PK
    id PlanId FK
    id MaterialId FK
    id UomId FK
    qty Quantity
    date PlannedDate
    id BoqItemId FK
  }
  pur_PurchaseRequest {
    bigint Id PK
    str50 PrNo
    id ProjectId FK
    date RequestDate
    date RequiredDate
    id RequestedBy FK
    id DepartmentId FK
    str1000 Purpose
    money EstimatedAmount
    id WorkflowInstanceId FK
    enum Status
  }
  pur_PurchaseRequestLine {
    bigint Id PK
    id PrId FK
    int LineNo
    id MaterialId FK
    str1000 Description
    id UomId FK
    qty Quantity
    money EstimatedUnitPrice
    id BoqItemId FK
    id CostCodeId FK
    date RequiredDate
    qty OrderedQuantity
  }
  pur_Rfq {
    bigint Id PK
    str50 RfqNo
    str255 Title
    enum RfqType
    id ProjectId FK
    id PurchaseRequestId FK
    id WorkPackageId FK
    int RoundNo
    id PreviousRoundId FK
    dt IssueDate
    dt DeadlineAt
    bit IsSealed
    dt ClosedAt
    id ClosedBy FK
    dt OpenedAt
    id OpenedBy FK
    id CurrencyId FK
    str500 DeliveryLocation
    text Terms
    enum Status
  }
  pur_RfqLine {
    bigint Id PK
    id RfqId FK
    int LineNo
    id MaterialId FK
    id BoqItemId FK
    id PrLineId FK
    str1000 Description
    str2000 Specification
    id UomId FK
    qty Quantity
  }
  pur_RfqInvitation {
    bigint Id PK
    id RfqId FK
    id PartnerId FK
    str255 ContactEmail
    str128 AccessTokenHash
    dt TokenExpiresAt
    dt InvitedAt
    dt EmailSentAt
    dt FirstViewedAt
    enum Status
  }
  pur_Quotation {
    bigint Id PK
    id RfqId FK
    id InvitationId FK
    id PartnerId FK
    int RevisionNo
    bit IsLatest
    dt SubmittedAt
    id SubmittedByUserId FK
    str150 SubmittedByName
    str64 SubmittedIp
    date ValidUntil
    int DeliveryDays
    str1000 PaymentTerms
    int WarrantyMonths
    money ShippingCost
    money OtherCost
    money DiscountAmount
    money SubtotalAmount
    money VatAmount
    money TotalAmount
    date ProposedStartDate
    int ProposedDurationDays
    text Note
    enum Status
  }
  pur_QuotationLine {
    bigint Id PK
    id QuotationId FK
    id RfqLineId FK
    qty Quantity
    money UnitPrice
    pct VatRate
    str150 BrandOffered
    str100 Origin
    int DeliveryDays
    str1000 Note
  }
  pur_BidEvaluation {
    bigint Id PK
    id RfqId FK
    id QuotationId FK
    id PartnerId FK
    dec PriceScore
    dec CapabilityScore
    dec ExperienceScore
    dec ScheduleScore
    dec QualityScore
    dec HistoryScore
    dec TotalScore
    int Rank
    id EvaluatorUserId FK
    str2000 Note
  }
  pur_RfqAward {
    bigint Id PK
    id RfqId FK
    id QuotationId FK
    id PartnerId FK
    money AwardedAmount
    str2000 Reason
    bit IsAiSuggested
    id WorkflowInstanceId FK
    dt ApprovedAt
    enum Status
  }
  pur_RfqAwardLine {
    bigint Id PK
    id AwardId FK
    id RfqLineId FK
    id QuotationLineId FK
    qty Quantity
    money UnitPrice
  }
  pur_PurchaseOrder {
    bigint Id PK
    str50 PoNo
    id ProjectId FK
    id SupplierPartnerId FK
    id RfqAwardId FK
    id ContractId FK
    date OrderDate
    date ExpectedDeliveryDate
    id DeliveryWarehouseId FK
    id CurrencyId FK
    str1000 PaymentTerms
    money SubtotalAmount
    money VatAmount
    money TotalAmount
    id WorkflowInstanceId FK
    enum Status
  }
  pur_PurchaseOrderLine {
    bigint Id PK
    id PoId FK
    int LineNo
    id MaterialId FK
    str1000 Description
    id UomId FK
    qty Quantity
    money UnitPrice
    pct VatRate
    id PrLineId FK
    id AwardLineId FK
    id BoqItemId FK
    id CostCodeId FK
    qty ReceivedQuantity
    qty ReturnedQuantity
    qty InvoicedQuantity
  }
  pur_Delivery {
    bigint Id PK
    id PoId FK
    str50 DeliveryNo
    date ExpectedDate
    date ActualDate
    str150 Carrier
    str30 VehicleNo
    str1000 Note
    enum Status
  }
  prj_Project ||--o{ pur_PurchasePlan : "ProjectId"
  pur_PurchasePlan ||--o{ pur_PurchasePlanLine : "PlanId"
  mat_Material ||--o{ pur_PurchasePlanLine : "MaterialId"
  mat_Uom ||--o{ pur_PurchasePlanLine : "UomId"
  est_BoqItem ||--o{ pur_PurchasePlanLine : "BoqItemId"
  prj_Project ||--o{ pur_PurchaseRequest : "ProjectId"
  core_AppUser ||--o{ pur_PurchaseRequest : "RequestedBy"
  core_Department ||--o{ pur_PurchaseRequest : "DepartmentId"
  wf_WorkflowInstance ||--o{ pur_PurchaseRequest : "WorkflowInstanceId"
  pur_PurchaseRequest ||--o{ pur_PurchaseRequestLine : "PrId"
  mat_Material ||--o{ pur_PurchaseRequestLine : "MaterialId"
  mat_Uom ||--o{ pur_PurchaseRequestLine : "UomId"
  est_BoqItem ||--o{ pur_PurchaseRequestLine : "BoqItemId"
  est_CostCode ||--o{ pur_PurchaseRequestLine : "CostCodeId"
  prj_Project ||--o{ pur_Rfq : "ProjectId"
  pur_PurchaseRequest ||--o{ pur_Rfq : "PurchaseRequestId"
  sub_WorkPackage ||--o{ pur_Rfq : "WorkPackageId"
  pur_Rfq ||--o{ pur_Rfq : "PreviousRoundId"
  core_AppUser ||--o{ pur_Rfq : "ClosedBy"
  core_AppUser ||--o{ pur_Rfq : "OpenedBy"
  core_Currency ||--o{ pur_Rfq : "CurrencyId"
  pur_Rfq ||--o{ pur_RfqLine : "RfqId"
  mat_Material ||--o{ pur_RfqLine : "MaterialId"
  est_BoqItem ||--o{ pur_RfqLine : "BoqItemId"
  pur_PurchaseRequestLine ||--o{ pur_RfqLine : "PrLineId"
  mat_Uom ||--o{ pur_RfqLine : "UomId"
  pur_Rfq ||--o{ pur_RfqInvitation : "RfqId"
  core_Partner ||--o{ pur_RfqInvitation : "PartnerId"
  pur_Rfq ||--o{ pur_Quotation : "RfqId"
  pur_RfqInvitation ||--o{ pur_Quotation : "InvitationId"
  core_Partner ||--o{ pur_Quotation : "PartnerId"
  core_AppUser ||--o{ pur_Quotation : "SubmittedByUserId"
  pur_Quotation ||--o{ pur_QuotationLine : "QuotationId"
  pur_RfqLine ||--o{ pur_QuotationLine : "RfqLineId"
  pur_Rfq ||--o{ pur_BidEvaluation : "RfqId"
  pur_Quotation ||--o{ pur_BidEvaluation : "QuotationId"
  core_Partner ||--o{ pur_BidEvaluation : "PartnerId"
  core_AppUser ||--o{ pur_BidEvaluation : "EvaluatorUserId"
  pur_Rfq ||--o{ pur_RfqAward : "RfqId"
  pur_Quotation ||--o{ pur_RfqAward : "QuotationId"
  core_Partner ||--o{ pur_RfqAward : "PartnerId"
  wf_WorkflowInstance ||--o{ pur_RfqAward : "WorkflowInstanceId"
  pur_RfqAward ||--o{ pur_RfqAwardLine : "AwardId"
  pur_RfqLine ||--o{ pur_RfqAwardLine : "RfqLineId"
  pur_QuotationLine ||--o{ pur_RfqAwardLine : "QuotationLineId"
  prj_Project ||--o{ pur_PurchaseOrder : "ProjectId"
  core_Partner ||--o{ pur_PurchaseOrder : "SupplierPartnerId"
  pur_RfqAward ||--o{ pur_PurchaseOrder : "RfqAwardId"
  ctr_Contract ||--o{ pur_PurchaseOrder : "ContractId"
  inv_Warehouse ||--o{ pur_PurchaseOrder : "DeliveryWarehouseId"
  core_Currency ||--o{ pur_PurchaseOrder : "CurrencyId"
  wf_WorkflowInstance ||--o{ pur_PurchaseOrder : "WorkflowInstanceId"
  pur_PurchaseOrder ||--o{ pur_PurchaseOrderLine : "PoId"
  mat_Material ||--o{ pur_PurchaseOrderLine : "MaterialId"
  mat_Uom ||--o{ pur_PurchaseOrderLine : "UomId"
  pur_PurchaseRequestLine ||--o{ pur_PurchaseOrderLine : "PrLineId"
  pur_RfqAwardLine ||--o{ pur_PurchaseOrderLine : "AwardLineId"
  est_BoqItem ||--o{ pur_PurchaseOrderLine : "BoqItemId"
  est_CostCode ||--o{ pur_PurchaseOrderLine : "CostCodeId"
  pur_PurchaseOrder ||--o{ pur_Delivery : "PoId"
```

## 13. M07 – Quản lý hợp đồng (thu & chi)

```mermaid
erDiagram
  ctr_Contract {
    bigint Id PK
    str50 ContractNo
    name ContractName
    enum ContractType
    enum Direction
    id ProjectId FK
    id PartnerId FK
    id ParentContractId FK
    date SignedDate
    date EffectiveDate
    date ExpiryDate
    id CurrencyId FK
    money OriginalValue
    money ApprovedVariationValue
    pct VatRate
    pct AdvancePercent
    pct RetentionPercent
    int WarrantyMonths
    enum PricingType
    id BoqId FK
    id WorkPackageId FK
    id RfqAwardId FK
    id TenderPackageId FK
    id OwnerUserId FK
    id WorkflowInstanceId FK
    text Note
    enum Status
  }
  ctr_Appendix {
    bigint Id PK
    id ContractId FK
    str50 AppendixNo
    enum AppendixType
    date SignedDate
    money ValueChange
    date NewExpiryDate
    text Description
    id WorkflowInstanceId FK
    enum Status
  }
  ctr_PaymentTerm {
    bigint Id PK
    id ContractId FK
    int TermNo
    str500 Description
    enum TermType
    pct Percent
    money Amount
    id MilestoneId FK
    int DueDays
    date PlannedDate
  }
  ctr_Guarantee {
    bigint Id PK
    id ContractId FK
    id TenderPackageId FK
    enum GuaranteeType
    str150 IssuingBank
    str100 GuaranteeNo
    money Amount
    date IssueDate
    date ExpiryDate
    id DocumentId FK
    enum Status
  }
  ctr_ContractLine {
    bigint Id PK
    id ContractId FK
    id BoqItemId FK
    qty ContractQuantity
    qty VariationQuantity
    money UnitPrice
    qty AcceptedQuantity
  }
  ctr_Variation {
    bigint Id PK
    id ProjectId FK
    id ContractId FK
    str50 VariationNo
    str255 Title
    text Reason
    enum VariationType
    money ProposedAmount
    money ApprovedAmount
    int TimeImpactDays
    id AppendixId FK
    id WorkflowInstanceId FK
    enum Status
  }
  ctr_VariationLine {
    bigint Id PK
    id VariationId FK
    id BoqItemId FK
    str1000 Description
    id UomId FK
    qty Quantity
    money UnitPrice
  }
  ctr_Liquidation {
    bigint Id PK
    id ContractId FK
    date LiquidationDate
    money FinalValue
    money PaidAmount
    money RetentionAmount
    text Note
    id DocumentId FK
    id WorkflowInstanceId FK
    enum Status
  }
  prj_Project ||--o{ ctr_Contract : "ProjectId"
  core_Partner ||--o{ ctr_Contract : "PartnerId"
  ctr_Contract ||--o{ ctr_Contract : "ParentContractId"
  core_Currency ||--o{ ctr_Contract : "CurrencyId"
  est_Boq ||--o{ ctr_Contract : "BoqId"
  sub_WorkPackage ||--o{ ctr_Contract : "WorkPackageId"
  pur_RfqAward ||--o{ ctr_Contract : "RfqAwardId"
  tnd_TenderPackage ||--o{ ctr_Contract : "TenderPackageId"
  core_AppUser ||--o{ ctr_Contract : "OwnerUserId"
  wf_WorkflowInstance ||--o{ ctr_Contract : "WorkflowInstanceId"
  ctr_Contract ||--o{ ctr_Appendix : "ContractId"
  wf_WorkflowInstance ||--o{ ctr_Appendix : "WorkflowInstanceId"
  ctr_Contract ||--o{ ctr_PaymentTerm : "ContractId"
  prj_Milestone ||--o{ ctr_PaymentTerm : "MilestoneId"
  ctr_Contract ||--o{ ctr_Guarantee : "ContractId"
  tnd_TenderPackage ||--o{ ctr_Guarantee : "TenderPackageId"
  doc_Document ||--o{ ctr_Guarantee : "DocumentId"
  ctr_Contract ||--o{ ctr_ContractLine : "ContractId"
  est_BoqItem ||--o{ ctr_ContractLine : "BoqItemId"
  prj_Project ||--o{ ctr_Variation : "ProjectId"
  ctr_Contract ||--o{ ctr_Variation : "ContractId"
  ctr_Appendix ||--o{ ctr_Variation : "AppendixId"
  wf_WorkflowInstance ||--o{ ctr_Variation : "WorkflowInstanceId"
  ctr_Variation ||--o{ ctr_VariationLine : "VariationId"
  est_BoqItem ||--o{ ctr_VariationLine : "BoqItemId"
  mat_Uom ||--o{ ctr_VariationLine : "UomId"
  ctr_Contract ||--o{ ctr_Liquidation : "ContractId"
  doc_Document ||--o{ ctr_Liquidation : "DocumentId"
  wf_WorkflowInstance ||--o{ ctr_Liquidation : "WorkflowInstanceId"
```

## 14. M10 – Quản lý kho

```mermaid
erDiagram
  inv_Warehouse {
    bigint Id PK
    code WarehouseCode
    name WarehouseName
    enum WarehouseType
    id ProjectId FK
    id BranchId FK
    str500 Address
    id KeeperUserId FK
    enum Status
  }
  inv_Lot {
    bigint Id PK
    id MaterialId FK
    str100 LotNo
    date ManufactureDate
    date ExpiryDate
  }
  inv_Serial {
    bigint Id PK
    id MaterialId FK
    str100 SerialNo
    id LotId FK
    id WarehouseId FK
    enum Status
  }
  inv_StockDocument {
    bigint Id PK
    str50 DocNo
    enum DocType
    id WarehouseId FK
    id CounterWarehouseId FK
    id TransferPairId FK
    id ProjectId FK
    id PoId FK
    id DeliveryId FK
    id PartnerId FK
    id IssuedToUserId FK
    id WbsItemId FK
    id StockCountId FK
    date DocDate
    id FiscalPeriodId FK
    str1000 Reason
    dt PostedAt
    id PostedBy FK
    enum Status
  }
  inv_StockDocumentLine {
    bigint Id PK
    id DocumentId FK
    int LineNo
    id MaterialId FK
    id LotId FK
    id SerialId FK
    id UomId FK
    qty Quantity
    qty BaseQuantity
    money UnitCost
    id PoLineId FK
    id BoqItemId FK
    id CostCodeId FK
    enum QcStatus
    str500 Note
  }
  inv_StockBalance {
    bigint Id PK
    id WarehouseId FK
    id MaterialId FK
    id LotId FK
    qty Quantity
    qty ReservedQuantity
    money AvgUnitCost
    money TotalValue
    dt LastMovementAt
  }
  inv_StockLedger {
    bigint Id PK
    id CompanyId FK
    id WarehouseId FK
    id MaterialId FK
    id LotId FK
    id DocumentLineId FK
    id ProjectId FK
    date MovementDate
    qty QtyIn
    qty QtyOut
    money UnitCost
    money ValueIn
    money ValueOut
    qty BalanceQty
  }
  inv_StockCount {
    bigint Id PK
    str50 CountNo
    id WarehouseId FK
    date CountDate
    str1000 Note
    enum Status
  }
  inv_StockCountLine {
    bigint Id PK
    id CountId FK
    id MaterialId FK
    id LotId FK
    qty SystemQuantity
    qty CountedQuantity
  }
  inv_MinStockLevel {
    bigint Id PK
    id WarehouseId FK
    id MaterialId FK
    qty MinQuantity
    qty ReorderQuantity
  }
  prj_Project ||--o{ inv_Warehouse : "ProjectId"
  core_Branch ||--o{ inv_Warehouse : "BranchId"
  core_AppUser ||--o{ inv_Warehouse : "KeeperUserId"
  mat_Material ||--o{ inv_Lot : "MaterialId"
  mat_Material ||--o{ inv_Serial : "MaterialId"
  inv_Lot ||--o{ inv_Serial : "LotId"
  inv_Warehouse ||--o{ inv_Serial : "WarehouseId"
  inv_Warehouse ||--o{ inv_StockDocument : "WarehouseId"
  inv_Warehouse ||--o{ inv_StockDocument : "CounterWarehouseId"
  inv_StockDocument ||--o{ inv_StockDocument : "TransferPairId"
  prj_Project ||--o{ inv_StockDocument : "ProjectId"
  pur_PurchaseOrder ||--o{ inv_StockDocument : "PoId"
  pur_Delivery ||--o{ inv_StockDocument : "DeliveryId"
  core_Partner ||--o{ inv_StockDocument : "PartnerId"
  core_AppUser ||--o{ inv_StockDocument : "IssuedToUserId"
  prj_WbsItem ||--o{ inv_StockDocument : "WbsItemId"
  inv_StockCount ||--o{ inv_StockDocument : "StockCountId"
  core_FiscalPeriod ||--o{ inv_StockDocument : "FiscalPeriodId"
  core_AppUser ||--o{ inv_StockDocument : "PostedBy"
  inv_StockDocument ||--o{ inv_StockDocumentLine : "DocumentId"
  mat_Material ||--o{ inv_StockDocumentLine : "MaterialId"
  inv_Lot ||--o{ inv_StockDocumentLine : "LotId"
  inv_Serial ||--o{ inv_StockDocumentLine : "SerialId"
  mat_Uom ||--o{ inv_StockDocumentLine : "UomId"
  pur_PurchaseOrderLine ||--o{ inv_StockDocumentLine : "PoLineId"
  est_BoqItem ||--o{ inv_StockDocumentLine : "BoqItemId"
  est_CostCode ||--o{ inv_StockDocumentLine : "CostCodeId"
  inv_Warehouse ||--o{ inv_StockBalance : "WarehouseId"
  mat_Material ||--o{ inv_StockBalance : "MaterialId"
  inv_Lot ||--o{ inv_StockBalance : "LotId"
  core_Company ||--o{ inv_StockLedger : "CompanyId"
  inv_Warehouse ||--o{ inv_StockLedger : "WarehouseId"
  mat_Material ||--o{ inv_StockLedger : "MaterialId"
  inv_Lot ||--o{ inv_StockLedger : "LotId"
  inv_StockDocumentLine ||--o{ inv_StockLedger : "DocumentLineId"
  prj_Project ||--o{ inv_StockLedger : "ProjectId"
  inv_Warehouse ||--o{ inv_StockCount : "WarehouseId"
  inv_StockCount ||--o{ inv_StockCountLine : "CountId"
  mat_Material ||--o{ inv_StockCountLine : "MaterialId"
  inv_Lot ||--o{ inv_StockCountLine : "LotId"
  inv_Warehouse ||--o{ inv_MinStockLevel : "WarehouseId"
  mat_Material ||--o{ inv_MinStockLevel : "MaterialId"
```

## 15. M11 – Quản lý thi công

```mermaid
erDiagram
  ops_SiteDiary {
    bigint Id PK
    id ProjectId FK
    date DiaryDate
    str50 WeatherMorning
    str50 WeatherAfternoon
    dec TemperatureC
    int ManpowerCount
    str2000 EquipmentSummary
    text WorkSummary
    text Issues
    text Instructions
    id ConfirmedBy FK
    dt ConfirmedAt
    enum Status
  }
  ops_SiteDiaryManpower {
    bigint Id PK
    id DiaryId FK
    id PartnerId FK
    str100 TradeName
    int HeadCount
  }
  ops_ProgressEntry {
    bigint Id PK
    id ProjectId FK
    id WbsItemId FK
    id BoqItemId FK
    id ContractId FK
    date EntryDate
    qty Quantity
    pct ProgressPercent
    id SiteDiaryId FK
    id ReportedBy FK
    id VerifiedBy FK
    str2000 Note
    enum Status
  }
  ops_QualityInspection {
    bigint Id PK
    id ProjectId FK
    str50 InspectionNo
    enum InspectionType
    id WbsItemId FK
    id StockDocumentId FK
    date InspectionDate
    id InspectorUserId FK
    text Findings
    enum Result
    enum Status
  }
  ops_NonConformance {
    bigint Id PK
    id ProjectId FK
    id InspectionId FK
    str50 NcrNo
    text Description
    enum Severity
    id ResponsiblePartnerId FK
    date DueDate
    dt ClosedAt
    enum Status
  }
  ops_SafetyRecord {
    bigint Id PK
    id ProjectId FK
    enum RecordType
    date RecordDate
    text Description
    enum Severity
    id ResponsiblePartnerId FK
    text CorrectiveAction
    enum Status
  }
  ops_Incident {
    bigint Id PK
    id ProjectId FK
    str50 IncidentNo
    dt IncidentAt
    enum IncidentType
    enum Severity
    str255 Location
    text Description
    int InjuredCount
    text RootCause
    text CorrectiveAction
    id ReportedBy FK
    enum Status
  }
  ops_SitePhoto {
    bigint Id PK
    id ProjectId FK
    id DocumentId FK
    dt TakenAt
    decimal96 Latitude
    decimal96 Longitude
    str500 Caption
    id WbsItemId FK
    id SiteDiaryId FK
    id IncidentId FK
    id CreatedBy FK
  }
  prj_Project ||--o{ ops_SiteDiary : "ProjectId"
  core_AppUser ||--o{ ops_SiteDiary : "ConfirmedBy"
  ops_SiteDiary ||--o{ ops_SiteDiaryManpower : "DiaryId"
  core_Partner ||--o{ ops_SiteDiaryManpower : "PartnerId"
  prj_Project ||--o{ ops_ProgressEntry : "ProjectId"
  prj_WbsItem ||--o{ ops_ProgressEntry : "WbsItemId"
  est_BoqItem ||--o{ ops_ProgressEntry : "BoqItemId"
  ctr_Contract ||--o{ ops_ProgressEntry : "ContractId"
  ops_SiteDiary ||--o{ ops_ProgressEntry : "SiteDiaryId"
  core_AppUser ||--o{ ops_ProgressEntry : "ReportedBy"
  core_AppUser ||--o{ ops_ProgressEntry : "VerifiedBy"
  prj_Project ||--o{ ops_QualityInspection : "ProjectId"
  prj_WbsItem ||--o{ ops_QualityInspection : "WbsItemId"
  inv_StockDocument ||--o{ ops_QualityInspection : "StockDocumentId"
  core_AppUser ||--o{ ops_QualityInspection : "InspectorUserId"
  prj_Project ||--o{ ops_NonConformance : "ProjectId"
  ops_QualityInspection ||--o{ ops_NonConformance : "InspectionId"
  core_Partner ||--o{ ops_NonConformance : "ResponsiblePartnerId"
  prj_Project ||--o{ ops_SafetyRecord : "ProjectId"
  core_Partner ||--o{ ops_SafetyRecord : "ResponsiblePartnerId"
  prj_Project ||--o{ ops_Incident : "ProjectId"
  core_AppUser ||--o{ ops_Incident : "ReportedBy"
  prj_Project ||--o{ ops_SitePhoto : "ProjectId"
  doc_Document ||--o{ ops_SitePhoto : "DocumentId"
  prj_WbsItem ||--o{ ops_SitePhoto : "WbsItemId"
  ops_SiteDiary ||--o{ ops_SitePhoto : "SiteDiaryId"
  ops_Incident ||--o{ ops_SitePhoto : "IncidentId"
  core_AppUser ||--o{ ops_SitePhoto : "CreatedBy"
```

## 16. M12 – Nghiệm thu, khối lượng & hồ sơ thanh toán

```mermaid
erDiagram
  acp_Acceptance {
    bigint Id PK
    str50 AcceptanceNo
    enum AcceptanceType
    id ProjectId FK
    id ContractId FK
    id PartnerId FK
    id MilestoneId FK
    id WbsItemId FK
    id InspectionId FK
    date PeriodFrom
    date PeriodTo
    date AcceptanceDate
    bit IsInternal
    money TotalAmount
    id WorkflowInstanceId FK
    dt ApprovedAt
    enum Status
  }
  acp_AcceptanceLine {
    bigint Id PK
    id AcceptanceId FK
    id BoqItemId FK
    id ContractLineId FK
    qty ContractQuantity
    qty PreviousQuantity
    qty CurrentQuantity
    money UnitPrice
    id VariationLineId FK
    str500 Note
  }
  acp_PaymentClaim {
    bigint Id PK
    str50 ClaimNo
    id ContractId FK
    id ProjectId FK
    enum Direction
    int PeriodNo
    date ClaimDate
    money GrossAmount
    money AdvanceRecovery
    money RetentionAmount
    money Deductions
    money VatAmount
    money CertifiedAmount
    date CertifiedDate
    id WorkflowInstanceId FK
    enum Status
  }
  acp_PaymentClaimAcceptance {
    bigint Id PK
    id ClaimId FK
    id AcceptanceId FK
    money Amount
  }
  acp_FinalSettlement {
    bigint Id PK
    id ContractId FK
    date SettlementDate
    money ContractValue
    money VariationValue
    money AcceptedValue
    money PaidValue
    money RetentionValue
    money FinalValue
    id WorkflowInstanceId FK
    enum Status
  }
  prj_Project ||--o{ acp_Acceptance : "ProjectId"
  ctr_Contract ||--o{ acp_Acceptance : "ContractId"
  core_Partner ||--o{ acp_Acceptance : "PartnerId"
  prj_Milestone ||--o{ acp_Acceptance : "MilestoneId"
  prj_WbsItem ||--o{ acp_Acceptance : "WbsItemId"
  ops_QualityInspection ||--o{ acp_Acceptance : "InspectionId"
  wf_WorkflowInstance ||--o{ acp_Acceptance : "WorkflowInstanceId"
  acp_Acceptance ||--o{ acp_AcceptanceLine : "AcceptanceId"
  est_BoqItem ||--o{ acp_AcceptanceLine : "BoqItemId"
  ctr_ContractLine ||--o{ acp_AcceptanceLine : "ContractLineId"
  ctr_VariationLine ||--o{ acp_AcceptanceLine : "VariationLineId"
  ctr_Contract ||--o{ acp_PaymentClaim : "ContractId"
  prj_Project ||--o{ acp_PaymentClaim : "ProjectId"
  wf_WorkflowInstance ||--o{ acp_PaymentClaim : "WorkflowInstanceId"
  acp_PaymentClaim ||--o{ acp_PaymentClaimAcceptance : "ClaimId"
  acp_Acceptance ||--o{ acp_PaymentClaimAcceptance : "AcceptanceId"
  ctr_Contract ||--o{ acp_FinalSettlement : "ContractId"
  wf_WorkflowInstance ||--o{ acp_FinalSettlement : "WorkflowInstanceId"
```

## 17. M15 – Thiết bị & tài sản

```mermaid
erDiagram
  eqp_Equipment {
    bigint Id PK
    code EquipmentCode
    name EquipmentName
    enum EquipmentType
    id CategoryId FK
    str100 Model
    str100 SerialNo
    str30 PlateNo
    enum OwnershipType
    id OwnerPartnerId FK
    date PurchaseDate
    money PurchaseCost
    int UsefulLifeMonths
    money ResidualValue
    id CurrentProjectId FK
    enum Condition
    enum Status
  }
  eqp_Assignment {
    bigint Id PK
    id EquipmentId FK
    id ProjectId FK
    date FromDate
    date ToDate
    money DailyRate
    id ResponsibleUserId FK
    enum Status
  }
  eqp_Maintenance {
    bigint Id PK
    id EquipmentId FK
    enum MaintenanceType
    date PlannedDate
    date PerformedDate
    id VendorPartnerId FK
    id ProjectId FK
    money Cost
    dec MeterReading
    str2000 Description
    enum Status
  }
  eqp_UsageLog {
    bigint Id PK
    id EquipmentId FK
    id ProjectId FK
    date UsageDate
    dec Hours
    dec FuelLiters
    str150 OperatorName
    str500 Note
  }
  eqp_Depreciation {
    bigint Id PK
    id EquipmentId FK
    id FiscalPeriodId FK
    money Amount
    money AccumulatedAmount
  }
  eqp_OperatingCost {
    bigint Id PK
    id EquipmentId FK
    id ProjectId FK
    date CostDate
    enum CostType
    money Amount
    str500 Description
  }
  core_LookupValue ||--o{ eqp_Equipment : "CategoryId"
  core_Partner ||--o{ eqp_Equipment : "OwnerPartnerId"
  prj_Project ||--o{ eqp_Equipment : "CurrentProjectId"
  eqp_Equipment ||--o{ eqp_Assignment : "EquipmentId"
  prj_Project ||--o{ eqp_Assignment : "ProjectId"
  core_AppUser ||--o{ eqp_Assignment : "ResponsibleUserId"
  eqp_Equipment ||--o{ eqp_Maintenance : "EquipmentId"
  core_Partner ||--o{ eqp_Maintenance : "VendorPartnerId"
  prj_Project ||--o{ eqp_Maintenance : "ProjectId"
  eqp_Equipment ||--o{ eqp_UsageLog : "EquipmentId"
  prj_Project ||--o{ eqp_UsageLog : "ProjectId"
  eqp_Equipment ||--o{ eqp_Depreciation : "EquipmentId"
  core_FiscalPeriod ||--o{ eqp_Depreciation : "FiscalPeriodId"
  eqp_Equipment ||--o{ eqp_OperatingCost : "EquipmentId"
  prj_Project ||--o{ eqp_OperatingCost : "ProjectId"
```

## 18. M13 – Tài chính & chi phí dự án

```mermaid
erDiagram
  fin_Budget {
    bigint Id PK
    id ProjectId FK
    str50 BudgetNo
    int VersionNo
    enum BudgetType
    id EstimateId FK
    money TotalAmount
    bit IsCurrent
    id WorkflowInstanceId FK
    dt ApprovedAt
    enum Status
  }
  fin_BudgetLine {
    bigint Id PK
    id BudgetId FK
    id CostCodeId FK
    id WbsItemId FK
    str500 Description
    money Amount
  }
  fin_ApInvoice {
    bigint Id PK
    str50 InvoiceNo
    str20 InvoiceSeries
    date InvoiceDate
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    id PoId FK
    id PaymentClaimId FK
    money SubtotalAmount
    money VatAmount
    date DueDate
    id FiscalPeriodId FK
    enum Status
  }
  fin_ArInvoice {
    bigint Id PK
    str50 InvoiceNo
    str20 InvoiceSeries
    date InvoiceDate
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    id PaymentClaimId FK
    money SubtotalAmount
    money VatAmount
    date DueDate
    id FiscalPeriodId FK
    enum Status
  }
  fin_Payable {
    bigint Id PK
    str50 PayableNo
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    enum SourceType
    id ApInvoiceId FK
    id PaymentClaimId FK
    id PaymentTermId FK
    str1000 Description
    money Amount
    money ScheduledAmount
    money PaidAmount
    date DueDate
    enum Status
  }
  fin_Receivable {
    bigint Id PK
    str50 ReceivableNo
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    enum SourceType
    id ArInvoiceId FK
    id PaymentClaimId FK
    str1000 Description
    money Amount
    money ReceivedAmount
    date DueDate
    enum Status
  }
  fin_ProjectLedger {
    bigint Id PK
    id CompanyId FK
    id ProjectId FK
    enum Category
    enum Stage
    id CostCodeId FK
    id WbsItemId FK
    id PartnerId FK
    date EntryDate
    money Amount
    str50 SourceType
    id SourceId
    id SourceLineId
    id FiscalPeriodId FK
    id ReversalOfId FK
    str500 Description
  }
  fin_CostForecast {
    bigint Id PK
    id ProjectId FK
    id CostCodeId FK
    date ForecastDate
    money EstimateToComplete
    str1000 Note
  }
  fin_LaborCostImport {
    bigint Id PK
    id ProjectId FK
    id FiscalPeriodId FK
    str100 HrOnlineBatchRef
    int EmployeeCount
    money Amount
    dt ImportedAt
  }
  prj_Project ||--o{ fin_Budget : "ProjectId"
  est_Estimate ||--o{ fin_Budget : "EstimateId"
  wf_WorkflowInstance ||--o{ fin_Budget : "WorkflowInstanceId"
  fin_Budget ||--o{ fin_BudgetLine : "BudgetId"
  est_CostCode ||--o{ fin_BudgetLine : "CostCodeId"
  prj_WbsItem ||--o{ fin_BudgetLine : "WbsItemId"
  core_Partner ||--o{ fin_ApInvoice : "PartnerId"
  prj_Project ||--o{ fin_ApInvoice : "ProjectId"
  ctr_Contract ||--o{ fin_ApInvoice : "ContractId"
  pur_PurchaseOrder ||--o{ fin_ApInvoice : "PoId"
  acp_PaymentClaim ||--o{ fin_ApInvoice : "PaymentClaimId"
  core_FiscalPeriod ||--o{ fin_ApInvoice : "FiscalPeriodId"
  core_Partner ||--o{ fin_ArInvoice : "PartnerId"
  prj_Project ||--o{ fin_ArInvoice : "ProjectId"
  ctr_Contract ||--o{ fin_ArInvoice : "ContractId"
  acp_PaymentClaim ||--o{ fin_ArInvoice : "PaymentClaimId"
  core_FiscalPeriod ||--o{ fin_ArInvoice : "FiscalPeriodId"
  core_Partner ||--o{ fin_Payable : "PartnerId"
  prj_Project ||--o{ fin_Payable : "ProjectId"
  ctr_Contract ||--o{ fin_Payable : "ContractId"
  fin_ApInvoice ||--o{ fin_Payable : "ApInvoiceId"
  acp_PaymentClaim ||--o{ fin_Payable : "PaymentClaimId"
  ctr_PaymentTerm ||--o{ fin_Payable : "PaymentTermId"
  core_Partner ||--o{ fin_Receivable : "PartnerId"
  prj_Project ||--o{ fin_Receivable : "ProjectId"
  ctr_Contract ||--o{ fin_Receivable : "ContractId"
  fin_ArInvoice ||--o{ fin_Receivable : "ArInvoiceId"
  acp_PaymentClaim ||--o{ fin_Receivable : "PaymentClaimId"
  core_Company ||--o{ fin_ProjectLedger : "CompanyId"
  prj_Project ||--o{ fin_ProjectLedger : "ProjectId"
  est_CostCode ||--o{ fin_ProjectLedger : "CostCodeId"
  prj_WbsItem ||--o{ fin_ProjectLedger : "WbsItemId"
  core_Partner ||--o{ fin_ProjectLedger : "PartnerId"
  core_FiscalPeriod ||--o{ fin_ProjectLedger : "FiscalPeriodId"
  fin_ProjectLedger ||--o{ fin_ProjectLedger : "ReversalOfId"
  prj_Project ||--o{ fin_CostForecast : "ProjectId"
  est_CostCode ||--o{ fin_CostForecast : "CostCodeId"
  prj_Project ||--o{ fin_LaborCostImport : "ProjectId"
  core_FiscalPeriod ||--o{ fin_LaborCostImport : "FiscalPeriodId"
```

## 19. M14 – Kế hoạch thanh toán tuần & ngân hàng

```mermaid
erDiagram
  pay_BankAccount {
    bigint Id PK
    code AccountCode
    str150 BankName
    str150 BankBranch
    str50 AccountNo
    str150 AccountName
    id CurrencyId FK
    money OpeningBalance
    date OpeningDate
    money MinimumBalance
    enum Status
  }
  pay_BankTransaction {
    bigint Id PK
    id BankAccountId FK
    date TxnDate
    enum Direction
    money Amount
    str1000 Description
    str255 CounterpartyName
    str100 Reference
    str100 ExternalRef
    enum Source
    id PaymentVoucherId FK
    id ReceivableId FK
    bit IsReconciled
    enum Status
  }
  pay_PaymentPlan {
    bigint Id PK
    str50 PlanNo
    smallint WeekYear
    smallint WeekNo
    date WeekStart
    date WeekEnd
    money TotalProposed
    money TotalApproved
    str2000 Note
    id WorkflowInstanceId FK
    dt ApprovedAt
    enum Status
  }
  pay_PaymentPlanLine {
    bigint Id PK
    id PlanId FK
    int LineNo
    id PayableId FK
    id PartnerId FK
    id ProjectId FK
    id ContractId FK
    str1000 Description
    money OpenAmountSnapshot
    money ProposedAmount
    money ApprovedAmount
    date DueDate
    enum Priority
    id SourceBankAccountId FK
    id ProposedBy FK
    enum Status
  }
  pay_PaymentOrder {
    bigint Id PK
    str50 OrderNo
    id PlanLineId FK
    id PayableId FK
    id PartnerId FK
    id PartnerBankAccountId FK
    id BankAccountId FK
    money Amount
    str100 BankReference
    dt SentAt
    dt ConfirmedAt
    id ConfirmedBy FK
    str1000 FailureReason
    enum Status
  }
  pay_PaymentVoucher {
    bigint Id PK
    str50 VoucherNo
    id PaymentOrderId FK
    date VoucherDate
    money Amount
    id FiscalPeriodId FK
    str1000 Description
    dt PostedAt
    enum Status
  }
  core_Currency ||--o{ pay_BankAccount : "CurrencyId"
  pay_BankAccount ||--o{ pay_BankTransaction : "BankAccountId"
  pay_PaymentVoucher ||--o{ pay_BankTransaction : "PaymentVoucherId"
  fin_Receivable ||--o{ pay_BankTransaction : "ReceivableId"
  wf_WorkflowInstance ||--o{ pay_PaymentPlan : "WorkflowInstanceId"
  pay_PaymentPlan ||--o{ pay_PaymentPlanLine : "PlanId"
  fin_Payable ||--o{ pay_PaymentPlanLine : "PayableId"
  core_Partner ||--o{ pay_PaymentPlanLine : "PartnerId"
  prj_Project ||--o{ pay_PaymentPlanLine : "ProjectId"
  ctr_Contract ||--o{ pay_PaymentPlanLine : "ContractId"
  pay_BankAccount ||--o{ pay_PaymentPlanLine : "SourceBankAccountId"
  core_AppUser ||--o{ pay_PaymentPlanLine : "ProposedBy"
  pay_PaymentPlanLine ||--o{ pay_PaymentOrder : "PlanLineId"
  fin_Payable ||--o{ pay_PaymentOrder : "PayableId"
  core_Partner ||--o{ pay_PaymentOrder : "PartnerId"
  core_PartnerBankAccount ||--o{ pay_PaymentOrder : "PartnerBankAccountId"
  pay_BankAccount ||--o{ pay_PaymentOrder : "BankAccountId"
  core_AppUser ||--o{ pay_PaymentOrder : "ConfirmedBy"
  pay_PaymentOrder ||--o{ pay_PaymentVoucher : "PaymentOrderId"
  core_FiscalPeriod ||--o{ pay_PaymentVoucher : "FiscalPeriodId"
```

## 20. M18 – Dynamic Dashboard & Report Builder

```mermaid
erDiagram
  rpt_DataSource {
    bigint Id PK
    code SourceCode
    name DisplayName
    str128 ViewName
    code ModuleCode
    str150 RequiredPermission
    str128 TenantColumn
    str128 CompanyColumn
    str128 ProjectColumn
    int MaxRows
    bit IsActive
  }
  rpt_DataSourceField {
    bigint Id PK
    id DataSourceId FK
    code FieldCode
    str128 ColumnName
    name DisplayName
    enum DataType
    bit IsFilterable
    bit IsGroupable
    str100 AllowedAggregates
    int SortOrder
  }
  rpt_DataSourceJoin {
    bigint Id PK
    id LeftSourceId FK
    id RightSourceId FK
    id LeftFieldId FK
    id RightFieldId FK
    enum JoinType
  }
  rpt_Dashboard {
    bigint Id PK
    name DashboardName
    str1000 Description
    id OwnerUserId FK
    bit IsShared
    bit IsDefault
    text LayoutJson
  }
  rpt_Widget {
    bigint Id PK
    id DashboardId FK
    str255 Title
    enum WidgetType
    id DataSourceId FK
    text QueryJson
    text VisualJson
    int PosX
    int PosY
    int Width
    int Height
  }
  rpt_Report {
    bigint Id PK
    name ReportName
    str1000 Description
    id DataSourceId FK
    text QueryJson
    id OwnerUserId FK
    bit IsShared
  }
  rpt_Share {
    bigint Id PK
    id DashboardId FK
    id ReportId FK
    id UserId FK
    id RoleId FK
    bit CanEdit
  }
  rpt_DataSource ||--o{ rpt_DataSourceField : "DataSourceId"
  rpt_DataSource ||--o{ rpt_DataSourceJoin : "LeftSourceId"
  rpt_DataSource ||--o{ rpt_DataSourceJoin : "RightSourceId"
  rpt_DataSourceField ||--o{ rpt_DataSourceJoin : "LeftFieldId"
  rpt_DataSourceField ||--o{ rpt_DataSourceJoin : "RightFieldId"
  core_AppUser ||--o{ rpt_Dashboard : "OwnerUserId"
  rpt_Dashboard ||--o{ rpt_Widget : "DashboardId"
  rpt_DataSource ||--o{ rpt_Widget : "DataSourceId"
  rpt_DataSource ||--o{ rpt_Report : "DataSourceId"
  core_AppUser ||--o{ rpt_Report : "OwnerUserId"
  rpt_Dashboard ||--o{ rpt_Share : "DashboardId"
  rpt_Report ||--o{ rpt_Share : "ReportId"
  core_AppUser ||--o{ rpt_Share : "UserId"
  core_Role ||--o{ rpt_Share : "RoleId"
```

## 21. AI – AI Gateway & Agents

```mermaid
erDiagram
  ai_Provider {
    bigint Id PK
    enum ProviderCode
    name DisplayName
    str500 BaseUrl
    str2000 ApiKeyEncrypted
    str100 DefaultModel
    bit IsActive
  }
  ai_UsageBudget {
    bigint Id PK
    id CompanyId FK
    str7 PeriodMonth
    id TokenLimit
    money CostLimit
    id UsedTokens
    money UsedCost
  }
  ai_Conversation {
    bigint Id PK
    id UserId FK
    enum AgentType
    str255 Title
  }
  ai_Message {
    bigint Id PK
    id ConversationId FK
    enum Role
    text Content
    text ToolCallsJson
    int TokensIn
    int TokensOut
  }
  ai_UsageLog {
    bigint Id PK
    id ProviderId FK
    id UserId FK
    str100 Model
    str50 Feature
    int TokensIn
    int TokensOut
    money Cost
  }
  ai_ActionProposal {
    bigint Id PK
    id ConversationId FK
    str100 ActionType
    str100 TargetEntity
    id TargetId
    text PayloadJson
    text Rationale
    str150 RequiredPermission
    id ConfirmedBy FK
    dt ConfirmedAt
    enum Status
  }
  core_Company ||--o{ ai_UsageBudget : "CompanyId"
  core_AppUser ||--o{ ai_Conversation : "UserId"
  ai_Conversation ||--o{ ai_Message : "ConversationId"
  ai_Provider ||--o{ ai_UsageLog : "ProviderId"
  core_AppUser ||--o{ ai_UsageLog : "UserId"
  ai_Conversation ||--o{ ai_ActionProposal : "ConversationId"
  core_AppUser ||--o{ ai_ActionProposal : "ConfirmedBy"
```
