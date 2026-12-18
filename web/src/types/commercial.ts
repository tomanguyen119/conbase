// Mirrors the phase-2 API contracts (Conbase.Application: Materials, Vendors, Rfqs, Sales, Estimates).
// DateOnly → 'yyyy-MM-dd' string, DateTime → ISO string, long/decimal → number.

// ---- Material master -------------------------------------------------------------------------------------------
/** V070: 1 fromUom = factor toUom; materialId null = shared by every material. */
export interface UomConversionDto { id: number; materialId: number | null; materialCode: string | null; materialName: string | null; fromUomId: number; fromUomCode: string; toUomId: number; toUomCode: string; factor: number }
export interface UomDto { id: number; uomCode: string; uomName: string; uomType: string; isSystem: boolean }
export interface CategoryDto { id: number; categoryCode: string; categoryName: string; englishName: string | null; sortOrder: number; materialCount: number }
export interface GroupDto { id: number; categoryId: number; groupCode: string; groupName: string; englishName: string | null }
export interface BrandDto { id: number; brandName: string; manufacturerId: number | null; manufacturerName: string | null }
export interface ManufacturerDto { id: number; manufacturerName: string; countryId: number | null; countryName: string | null; partnerId: number | null; website: string | null }
export interface ClassificationSystemDto { id: number; systemCode: string; systemName: string; edition: string | null; publisher: string | null }
export interface CountryDto { id: number; countryCode: string; countryName: string }
export interface MaterialCatalog {
  uoms: UomDto[]; categories: CategoryDto[]; groups: GroupDto[]; brands: BrandDto[]; manufacturers: ManufacturerDto[];
  classificationSystems: ClassificationSystemDto[]; countries: CountryDto[];
}
export interface MaterialListItem {
  id: number; materialCode: string; materialName: string; specification: string | null; categoryId: number; categoryName: string; groupName: string | null;
  brandName: string | null; baseUomCode: string; status: string; internationalCodes: number; verifiedCodes: number; lastPrice: number | null; lastPriceDate: string | null; trackSerial?: boolean;
}
export interface MaterialCodeDto {
  id: number; codeType: string; code: string; companyId: number | null; companyName: string | null; partnerId: number | null; partnerName: string | null;
  manufacturerId: number | null; manufacturerName: string | null; classificationSystemId: number | null; systemCode: string | null; systemName: string | null;
  isVerified: boolean; verifiedByName: string | null; verifiedAt: string | null; note: string | null; createdBy: number | null;
}
export interface PriceDto {
  id: number; priceDate: string; unitPrice: number; currencyCode: string; uomCode: string; partnerId: number | null; partnerName: string | null;
  sourceType: string; projectId: number | null; projectCode: string | null;
}
export interface VendorOfMaterialDto { partnerId: number; partnerName: string; vendorMaterialCode: string | null; leadTimeDays: number | null; minOrderQty: number | null }
export interface MaterialDetail {
  id: number; materialCode: string; materialName: string; englishName: string | null; categoryId: number; categoryName: string; groupId: number | null; groupName: string | null;
  specification: string | null; brandId: number | null; brandName: string | null; manufacturerId: number | null; manufacturerName: string | null;
  originCountryId: number | null; originCountryName: string | null; baseUomId: number; baseUomCode: string; standardDescription: string | null;
  technicalSpecification: string | null; isStockItem: boolean; trackLot: boolean; trackSerial: boolean; status: string; rowVersion: string; createdAt: string;
  codes: MaterialCodeDto[]; prices: PriceDto[]; vendors: VendorOfMaterialDto[];
}
export interface MaterialInput {
  materialCode: string | null; materialName: string; englishName: string | null; categoryId: number; groupId: number | null; specification: string | null;
  brandId: number | null; manufacturerId: number | null; originCountryId: number | null; baseUomId: number; standardDescription: string | null;
  technicalSpecification: string | null; isStockItem: boolean; trackLot: boolean; trackSerial: boolean; rowVersion: string | null;
}
export interface MaterialCodeInput { codeType: string; code: string; partnerId: number | null; manufacturerId: number | null; classificationSystemId: number | null; note: string | null }
export interface ManualPriceInput { partnerId: number | null; uomId: number; unitPrice: number; currencyCode: string; priceDate: string; projectId: number | null; sourceType: string }
export interface DuplicateCandidate { id: number; materialCode: string; materialName: string; specification: string | null; brandName: string | null; baseUomCode: string; exactMatch: boolean }

// ---- Vendors / supplier portal ---------------------------------------------------------------------------------
export interface VendorRegistrationInput {
  tenantCode: string; companyName: string; taxCode: string; email: string; phone: string | null; address: string | null; vendorType: string; description: string | null;
}
export interface VendorRegistrationReceipt { registrationNo: string; message: string }
export interface VendorRegistrationDto {
  id: number; registrationNo: string; companyName: string; taxCode: string; email: string; phone: string | null; address: string | null; vendorType: string;
  description: string | null; createdAt: string; reviewedByName: string | null; reviewedAt: string | null; partnerId: number | null; partnerName: string | null; status: string;
}
export interface ApproveRegistrationResult { partnerId: number; partnerCode: string; portalUserId: number | null; portalUserName: string | null; temporaryPassword: string | null }
export interface VendorListItem {
  partnerId: number; partnerCode: string; partnerName: string; taxCode: string | null; isSupplier: boolean; isSubcontractor: boolean; partnerStatus: string;
  approvalStatus: string | null; legalDocuments: number; expiringDocuments: number; expiredDocuments: number; materials: number; portalUsers: number;
}
export interface VendorProfileDto {
  id: number; establishedYear: number | null; charterCapital: number | null; employeeCount: number | null; supplyCapacity: string | null; serviceAreas: string | null;
  certifications: string | null; approvalStatus: string; approvedByName: string | null; approvedAt: string | null; rowVersion: string;
}
export interface LegalDocumentDto {
  id: number; docType: string; docNo: string | null; issueDate: string | null; expiryDate: string | null; documentId: number | null; documentTitle: string | null;
  verifiedByName: string | null; verifiedAt: string | null; createdAt: string;
}
export interface VendorMaterialDto { id: number; materialId: number; materialCode: string; materialName: string; baseUomCode: string; vendorMaterialCode: string | null; leadTimeDays: number | null; minOrderQty: number | null; isActive: boolean }
export interface VendorTradeDto { id: number; tradeId: number; tradeName: string; experienceYears: number | null; maxContractValue: number | null }
export interface PortalUserDto { id: number; userName: string; fullName: string; email: string; userType: string; status: string; lastLoginAt: string | null }
export interface VendorDetail {
  partnerId: number; partnerCode: string; partnerName: string; taxCode: string | null; address: string | null; phone: string | null; email: string | null;
  isSupplier: boolean; isSubcontractor: boolean; partnerStatus: string; profile: VendorProfileDto | null; legalDocuments: LegalDocumentDto[];
  materials: VendorMaterialDto[]; trades: VendorTradeDto[]; portalUsers: PortalUserDto[];
}
export interface VendorProfileInput {
  establishedYear: number | null; charterCapital: number | null; employeeCount: number | null; supplyCapacity: string | null; serviceAreas: string | null;
  certifications: string | null; rowVersion: string | null;
}
export interface LegalDocumentInput { docType: string; docNo: string | null; issueDate: string | null; expiryDate: string | null; documentId: number | null }
export interface ExpiringDocumentDto { id: number; partnerId: number; partnerName: string; docType: string; docNo: string | null; expiryDate: string; daysLeft: number }

// ---- RFQ ------------------------------------------------------------------------------------------------------
export interface RfqListItem {
  id: number; rfqNo: string; title: string; rfqType: string; projectId: number; projectCode: string; projectName: string; deadlineAt: string; status: string;
  invited: number; submitted: number; currencyCode: string;
}
export interface RfqLineDto { id: number; lineNo: number; materialId: number | null; materialCode: string | null; description: string; specification: string | null; uomId: number; uomCode: string; quantity: number; prLineId?: number | null; boqItemId?: number | null }
export interface InvitationDto { id: number; partnerId: number; partnerName: string; contactEmail: string; invitedAt: string; firstViewedAt: string | null; status: string; lastSubmittedAt: string | null; revisions: number }
export interface QuotationSummaryDto {
  id: number; partnerId: number; partnerName: string; revisionNo: number; submittedAt: string; submittedByName: string;
  /** null while the RFQ is sealed */ totalAmount: number | null; deliveryDays: number | null; validUntil: string | null; status: string;
}
export interface AwardDto { id: number; quotationId: number; partnerId: number; partnerName: string; awardedAmount: number; reason: string | null; status: string; workflowInstanceId: number | null; approvedAt: string | null; createdAt: string }
export interface RfqDetail {
  id: number; rfqNo: string; title: string; rfqType: string; projectId: number; projectCode: string; projectName: string; roundNo: number; issueDate: string | null;
  deadlineAt: string; isSealed: boolean; closedAt: string | null; openedAt: string | null; openedByName: string | null; currencyCode: string;
  deliveryLocation: string | null; terms: string | null; status: string; rowVersion: string; createdAt: string; createdBy: number | null; pricesVisible: boolean;
  purchaseRequestId: number | null; prNo: string | null; workPackageId: number | null; workPackageCode: string | null;
  lines: RfqLineDto[]; invitations: InvitationDto[]; quotations: QuotationSummaryDto[]; awards: AwardDto[];
}
export interface RfqLineInput { materialId: number | null; description: string | null; specification: string | null; uomId: number | null; quantity: number }
export interface RfqInput {
  projectId: number; title: string; rfqType: string; deadlineAt: string; currencyCode: string; deliveryLocation: string | null; terms: string | null;
  lines: RfqLineInput[]; rowVersion: string | null;
}
export interface EvaluationInput { quotationId: number; capabilityScore: number; experienceScore: number; scheduleScore: number; qualityScore: number; historyScore: number; note: string | null }
export interface ComparisonCell { quotationId: number; unitPrice: number | null; vatRate: number | null; amount: number | null; brandOffered: string | null; origin: string | null; isLowest: boolean }
export interface ComparisonLine { rfqLineId: number; lineNo: number; description: string; uomCode: string; quantity: number; referencePrice: number | null; cells: ComparisonCell[] }
export interface ComparisonSupplier {
  quotationId: number; partnerId: number; partnerName: string; revisionNo: number; subtotalAmount: number; vatAmount: number; shippingCost: number; otherCost: number;
  discountAmount: number; totalAmount: number; deliveryDays: number | null; paymentTerms: string | null; warrantyMonths: number | null; validUntil: string | null;
  quotedLines: number; isLowestTotal: boolean; priceScore: number; averageScore: number | null; evaluations: number; rank: number | null;
}
export interface ComparisonDto { rfqId: number; currencyCode: string; suppliers: ComparisonSupplier[]; lines: ComparisonLine[] }

export interface PortalRfqListItem {
  id: number; rfqNo: string; title: string; companyName: string; projectName: string; deadlineAt: string; rfqStatus: string; invitationStatus: string;
  lastSubmittedAt: string | null; myTotal: number | null; canSubmit: boolean;
}
export interface QuotationLineDto { rfqLineId: number; quantity: number; unitPrice: number; vatRate: number; amount: number; brandOffered: string | null; origin: string | null; deliveryDays: number | null; note: string | null }
export interface PortalQuotationDto {
  id: number; revisionNo: number; submittedAt: string; submittedByName: string; validUntil: string | null; deliveryDays: number | null; paymentTerms: string | null;
  warrantyMonths: number | null; shippingCost: number; otherCost: number; discountAmount: number; subtotalAmount: number; vatAmount: number; totalAmount: number;
  note: string | null; status: string; lines: QuotationLineDto[];
}
export interface PortalRfqDetail {
  id: number; rfqNo: string; title: string; rfqType: string; companyName: string; projectName: string; deliveryLocation: string | null; terms: string | null;
  deadlineAt: string; currencyCode: string; rfqStatus: string; invitationStatus: string; canSubmit: boolean; result: string | null;
  lines: RfqLineDto[]; myQuotations: PortalQuotationDto[];
}
export interface QuotationLineInput { rfqLineId: number; unitPrice: number; vatRate: number; brandOffered: string | null; origin: string | null; deliveryDays: number | null; note: string | null }
export interface QuotationInput {
  validUntil: string | null; deliveryDays: number | null; paymentTerms: string | null; warrantyMonths: number | null; shippingCost: number; otherCost: number;
  discountAmount: number; note: string | null; lines: QuotationLineInput[];
}

// ---- CRM / tender ---------------------------------------------------------------------------------------------
export interface OpportunityListItem {
  id: number; opportunityCode: string; opportunityName: string; customerPartnerId: number; customerName: string; estimatedValue: number; winProbability: number;
  expectedRevenue: number; expectedAwardDate: string | null; ownerUserId: number; ownerName: string; stage: string; openActivities: number;
}
export interface ActivityDto {
  id: number; activityType: string; subject: string; description: string | null; partnerId: number | null; partnerName: string | null; contactId: number | null;
  contactName: string | null; opportunityId: number | null; opportunityName: string | null; scheduledAt: string | null; completedAt: string | null;
  ownerUserId: number; ownerName: string; outcome: string | null; status: string;
}
export interface LinkedTenderDto { id: number; packageCode: string; packageName: string; bidPrice: number | null; status: string }
export interface OpportunityDetail {
  id: number; opportunityCode: string; opportunityName: string; customerPartnerId: number; customerName: string; investorPartnerId: number | null; investorName: string | null;
  contactId: number | null; contactName: string | null; sourceId: number | null; sourceName: string | null; projectTypeId: number | null; projectTypeName: string | null;
  location: string | null; estimatedValue: number; winProbability: number; expectedRevenue: number; expectedAwardDate: string | null; ownerUserId: number; ownerName: string;
  stage: string; lostReason: string | null; convertedProjectId: number | null; convertedProjectCode: string | null; description: string | null; rowVersion: string;
  createdAt: string; activities: ActivityDto[]; tenders: LinkedTenderDto[];
}
export interface OpportunityInput {
  opportunityCode: string | null; opportunityName: string; customerPartnerId: number; investorPartnerId: number | null; contactId: number | null; sourceId: number | null;
  projectTypeId: number | null; location: string | null; estimatedValue: number; winProbability: number; expectedAwardDate: string | null; ownerUserId: number | null;
  description: string | null; rowVersion: string | null;
}
export interface PipelineStage { stage: string; count: number; estimatedValue: number; expectedRevenue: number }
export interface ActivityInput {
  activityType: string; subject: string; description: string | null; partnerId: number | null; contactId: number | null; opportunityId: number | null;
  scheduledAt: string | null; ownerUserId: number | null;
}

export interface TenderListItem {
  id: number; packageCode: string; packageName: string; investorPartnerId: number; investorName: string; estimatedValue: number; bidPrice: number | null;
  submissionDeadline: string | null; ownerUserId: number; ownerName: string; status: string; tasksDone: number; tasksTotal: number;
}
export interface TenderTaskDto { id: number; title: string; assigneeUserId: number | null; assigneeName: string | null; dueDate: string | null; doneAt: string | null; status: string }
export interface PriceRevisionDto {
  id: number; revisionNo: number; estimateId: number | null; estimateNo: string | null; bidPrice: number; discountPct: number; reason: string | null;
  workflowInstanceId: number | null; status: string; createdAt: string; createdByName: string | null;
}
export interface CompetitorDto { id: number; partnerId: number | null; competitorName: string; bidPrice: number | null; technicalScore: number | null; rank: number | null; isWinner: boolean; note: string | null }
export interface LinkedBoqDto { id: number; boqNo: string; boqName: string; versionNo: number; totalAmount: number; status: string }
export interface TenderDetail {
  id: number; packageCode: string; packageName: string; projectId: number | null; projectCode: string | null; opportunityId: number | null; opportunityName: string | null;
  investorPartnerId: number; investorName: string; estimatedValue: number; plannedBudget: number; bidSecurityAmount: number; issueDate: string | null;
  submissionDeadline: string | null; openingDate: string | null; ownerUserId: number; ownerName: string; contractType: string | null; bidPrice: number | null;
  bidPriceApprovedAt: string | null; resultDate: string | null; resultNote: string | null; status: string; rowVersion: string; createdAt: string;
  tasks: TenderTaskDto[]; revisions: PriceRevisionDto[]; competitors: CompetitorDto[]; boqs: LinkedBoqDto[];
}
export interface TenderInput {
  packageCode: string | null; packageName: string; projectId: number | null; opportunityId: number | null; investorPartnerId: number; estimatedValue: number;
  plannedBudget: number; bidSecurityAmount: number; issueDate: string | null; submissionDeadline: string | null; openingDate: string | null; ownerUserId: number | null;
  contractType: string | null; rowVersion: string | null;
}

// ---- BOQ / estimate -------------------------------------------------------------------------------------------
export interface BoqListItem {
  id: number; boqNo: string; boqName: string; boqType: string; projectId: number | null; projectCode: string | null; tenderPackageId: number | null; packageCode: string | null;
  versionNo: number; totalAmount: number; currencyCode: string; isLocked: boolean; status: string; items: number; projectName: string | null; packageName: string | null;
  createdAt: string | null;
}
export interface BoqItemDto {
  id: number; parentItemId: number | null; itemNo: string; itemType: string; description: string; specification: string | null; uomId: number | null; uomCode: string | null;
  quantity: number; unitPrice: number; amount: number; materialId: number | null; materialCode: string | null; costCodeId: number | null; costCode: string | null; sortOrder: number;
  /** V066: WBS item of the line (project BOQs – above all CONSTRUCTION BOQs). */
  wbsItemId?: number | null; wbsCode?: string | null; wbsName?: string | null;
}
export interface EstimateDto {
  id: number; estimateNo: string; estimateType: string; projectId: number | null; tenderPackageId: number | null; boqId: number; boqNo: string; versionNo: number;
  directCost: number; overheadPct: number; profitPct: number; vatPct: number; overheadAmount: number; profitAmount: number; vatAmount: number; totalAmount: number;
  approvedAt: string | null; status: string; createdBy: number | null; createdByName: string | null; createdAt: string;
  boqStatus?: string | null; boqContentRevision?: number | null; isStale?: boolean;
  /** V077: the cost summary template used (null + compat = the former fixed formula). */
  calcTemplateId?: number | null; calcTemplateName?: string | null; calcTemplateIsCompat?: boolean;
  /** V081: the COST_ESTIMATE approval request, once submitted. */
  workflowInstanceId?: number | null;
}
export interface BoqDetail {
  id: number; boqNo: string; boqName: string; boqType: string; projectId: number | null; projectCode: string | null; projectName: string | null; tenderPackageId: number | null;
  packageCode: string | null; packageName: string | null; sourceBoqId: number | null; versionNo: number; currencyCode: string; totalAmount: number; isLocked: boolean;
  status: string; rowVersion: string; createdBy: number | null; createdAt: string; items: BoqItemDto[]; estimates: EstimateDto[];
  /** Estimate dossier of the version (V075); a dossier version is approved through the review workflow (V080). */
  estimateFileId?: number | null; fileNo?: string | null; variantCode?: string | null;
}
export interface BoqItemInput {
  parentItemId: number | null; itemNo: string; itemType: string; description: string; specification: string | null; uomId: number | null; quantity: number;
  unitPrice: number; materialId: number | null; costCodeId: number | null; sortOrder: number;
  /** V066: omitted or null clears the link – the editor always sends the current value. */
  wbsItemId?: number | null;
}
/** A CBS node (est.CostCode, shared by the tenant's companies). The attributes after isActive come with V061. */
export interface CostCodeDto {
  id: number; costCode: string; costName: string; parentId: number | null; costElement: string; isActive: boolean;
  description?: string | null; costBehavior?: string; variability?: string; defaultUomId?: number | null; defaultUomCode?: string | null;
  allocationRule?: string; isTimeRelated?: boolean; sortOrder?: number; rowVersion?: string | null;
}
export interface CostCodeInput {
  costCode: string; costName: string; parentId: number | null; costElement: string; description: string | null; costBehavior: string; variability: string;
  defaultUomId: number | null; allocationRule: string; isTimeRelated: boolean; sortOrder: number; rowVersion?: string | null;
}
export interface CostCodeDefaultsResult { added: number; skipped: number; items: CostCodeDto[] }

/** A status change of a tender package (V046). */
export interface TenderHistoryDto { id: number; fromStatus: string | null; toStatus: string; resultDate: string | null; bidPrice: number | null; note: string | null; isBackfill: boolean; createdAt: string; createdByName: string | null }
export interface TenderResultRow {
  id: number; packageCode: string; packageName: string; investorPartnerId: number; investorName: string; estimatedValue: number; bidPrice: number | null; resultDate: string | null;
  status: string; resultNote: string | null; projectId: number | null; projectCode: string | null; winnerName: string | null; winnerPrice: number | null; competitorCount: number; gapPct: number | null;
}
export interface TenderResultsReport {
  from: string | null; to: string | null; truncated: boolean;
  summary: { finished: number; won: number; lost: number; cancelled: number; winRate: number | null; wonValue: number; lostValue: number; avgGapLostPct: number | null };
  packages: TenderResultRow[];
  investors: { investorPartnerId: number; investorName: string; won: number; lost: number; cancelled: number; winRate: number | null; wonValue: number }[];
  competitors: { partnerId: number | null; competitorName: string; met: number; wins: number; winsAgainstUs: number; avgPriceVsOursPct: number | null }[];
}

// ---- V066: commercial ↔ construction BOQ mapping, profit by WBS, change orders ------------------------------------
export interface BoqMappingHead {
  id: number; projectId: number; versionNo: number; status: string; effectiveDate: string | null; reason: string | null; workflowInstanceId: number | null;
  approvedAt: string | null; createdAt: string; createdBy: number | null; createdByName: string | null; lines: number; rowVersion: string;
}
export interface BoqMappingLineView {
  id: number; commercialBoqItemId: number; commercialItemNo: string; commercialDescription: string; constructionBoqItemId: number | null;
  constructionItemNo: string | null; constructionDescription: string | null; wbsItemId: number | null; resolvedWbsItemId: number | null; wbsCode: string | null;
  wbsName: string | null; method: string; rate: number | null; value: number | null; quantity: number | null; allocated: number; note: string | null; sortOrder: number;
}
export interface BoqMappingDetail { head: BoqMappingHead; lines: BoqMappingLineView[]; allocated: number }
export interface CommercialItemView {
  id: number; boqId: number; boqNo: string; boqVersion: number; boqStatus: string; contractId: number | null; contractNo: string | null; itemNo: string;
  description: string; uomCode: string | null; quantity: number; unitPrice: number; amount: number; variationAmount: number; allocated: number; unallocated: number;
}
export interface ConstructionItemRow {
  id: number; boqId: number; boqNo: string; boqVersion: number; boqStatus: string; itemNo: string; description: string; uomCode: string | null; quantity: number;
  amount: number; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; costCodeId: number | null; costCode: string | null;
}
export interface MappingAlert { code: string; severity: 'warning' | 'info'; message: string; wbsCodes: string[] }
export interface BoqMappingOverview {
  projectId: number; currencyCode: string; decimals: number; current: BoqMappingHead | null; open: BoqMappingHead | null; versions: BoqMappingHead[];
  commercialItems: CommercialItemView[]; constructionItems: ConstructionItemRow[]; alerts: MappingAlert[];
}
export interface BoqMappingLineInput {
  commercialBoqItemId: number; constructionBoqItemId: number | null; wbsItemId: number | null; method: string; rate: number | null; value: number | null;
  quantity: number | null; note: string | null;
}
export interface BoqMappingInput { effectiveDate: string | null; reason: string | null; lines: BoqMappingLineInput[]; rowVersion: string }
export interface ProfitWbsRow {
  wbsItemId: number | null; parentId: number | null; level: number; wbsCode: string | null; wbsName: string | null; contractRevenue: number; variationRevenue: number;
  revenue: number; budget: number; committed: number; actual: number; estimateToComplete: number; estimateAtCompletion: number; forecastProfit: number;
  margin: number | null; noRevenue: boolean;
}
export interface ProfitCommercialRow {
  itemId: number; contractId: number | null; contractNo: string | null; boqNo: string; itemNo: string; description: string; contractRevenue: number;
  variationRevenue: number; revenue: number; mapped: number; estimateAtCompletion: number; forecastProfit: number; margin: number | null;
}
export interface ProfitContractRow { contractId: number | null; contractNo: string | null; revenue: number; estimateAtCompletion: number; forecastProfit: number; margin: number | null }
export interface Profitability {
  projectId: number; currencyCode: string; mappingVersion: number | null; contractRevenue: number; approvedVariation: number; ledgerRevenue: number; boqRevenue: number;
  allocatedRevenue: number; unmappedRevenue: number; budget: number; committed: number; actual: number; estimateToComplete: number; estimateAtCompletion: number;
  unallocatedCost: number; forecastProfit: number; margin: number | null; wbs: ProfitWbsRow[]; commercial: ProfitCommercialRow[]; contracts: ProfitContractRow[];
  warnings: string[];
}
export interface ChangeOrderRow { kind: string; id: number; documentNo: string; title: string; status: string; amount: number | null; date: string; reference: string | null }
