import { getApiAuthHeaders } from "../../multifamily-lbp/api/client";

export type Opportunity = {
  id: string;
  title: string | null;
  agency: string | null;
  naics: string | null;
  score: number | null;
  postedDate: string | null;
  deadlineDate: string | null;
  solicitationNumber: string | null;
  setAside: string | null;
  summary: string | null;
  overview: string | null;
  description: string | null;
  responseType: string | null;
  opportunityType: string | null;
  placeOfPerformance: string | null;
  matchReason: string | null;
  inPipeline: boolean | null;
  cleatusUrl: string | null;
  sourceUrl: string | null;
};

export type RecommendationList = {
  items: Opportunity[];
  hasMore: boolean;
  nextCursor: string | null;
};

export type CleatErrorBody = {
  error?: string;
  message?: string;
};

export type Closeout = {
  pursuitId: string;
  opportunityId: string | null;
  outcome: string;
  reasonCode: string | null;
  note: string | null;
  updatedAt: string;
  cleatusSyncedAt: string | null;
  closedByUserId: string | null;
  closedByName: string | null;
  closedByEmail: string | null;
  closedAt: string | null;
};

export type CloseoutResponse = {
  error?: string | null;
  message?: string | null;
  cleatusUpdated: boolean;
  closeout: Closeout;
};

export class CleatApiError extends Error {
  status: number;
  errorCode: string | null;

  constructor(status: number, body: CleatErrorBody | null) {
    super(body?.message ?? `Request failed (${status})`);
    this.name = "CleatApiError";
    this.status = status;
    this.errorCode = body?.error ?? null;
  }

  get isMissingKey(): boolean {
    return this.status === 503 && this.errorCode === "cleat_api_key_missing";
  }

  get isExpiredKey(): boolean {
    return this.errorCode === "api_key_expired";
  }

  get isForbidden(): boolean {
    return this.status === 403;
  }
}

export class CloseoutSyncError extends CleatApiError {
  closeout: Closeout;

  constructor(status: number, body: CloseoutResponse) {
    super(status, { error: body.error ?? undefined, message: body.message ?? undefined });
    this.name = "CloseoutSyncError";
    this.closeout = body.closeout;
  }
}

export async function fetchRecommendations(
  minScore = 80,
  cursor?: string | null,
): Promise<RecommendationList> {
  const params = new URLSearchParams({ minScore: String(minScore) });
  if (cursor) {
    params.set("cursor", cursor);
  }
  return getJson<RecommendationList>(`/api/cleat/recommendations?${params.toString()}`);
}

export type CleatKeyStatus = {
  configured: boolean;
  expired: boolean;
  expiryAvailable: boolean;
  expiresAt: string | null;
  daysUntilExpiry: number | null;
  warnWithin30Days: boolean;
  message: string | null;
};

export async function fetchCleatStatus(): Promise<CleatKeyStatus> {
  return getJson<CleatKeyStatus>("/api/cleat/status");
}

export type SalesAuditEntry = {
  id: number;
  userId: string | null;
  userName: string | null;
  userEmail: string | null;
  action: string;
  entityType: string;
  entityId: string;
  payloadSummary: string | null;
  success: boolean;
  timestamp: string;
};

export async function fetchSalesAudit(limit = 50): Promise<{ items: SalesAuditEntry[] }> {
  return getJson<{ items: SalesAuditEntry[] }>(
    `/api/cleat/audit?limit=${encodeURIComponent(String(limit))}`,
  );
}

export type SkillCategory = {
  id: string;
  name: string;
};

export type SavedSearchFilters = {
  query?: string | null;
  naicsCodes?: string | null;
  setAsides?: string | null;
  agencies?: string | null;
  states?: string | null;
  contractSources?: string | null;
  postedSince?: string | null;
  dueBefore?: string | null;
  status?: string | null;
  noticeTypes?: string | null;
  sortBy?: string | null;
};

export type PromptMeta = {
  tags: string[];
  description: string | null;
  minScore: number | null;
  createdByUserId: string | null;
  createdByName: string | null;
  createdByEmail: string | null;
  updatedByUserId: string | null;
  updatedByName: string | null;
  updatedByEmail: string | null;
  createdAt: string | null;
  updatedAt: string | null;
  runCount: number;
  lastRunAt: string | null;
  lastResultCount: number | null;
  lastAvgScore: number | null;
  avgScore: number | null;
  lastInPipelineCount: number | null;
};

export type PromptLibraryItem = {
  id: string;
  type: "skill" | "saved_search" | string;
  title: string | null;
  promptText: string | null;
  categoryId: string | null;
  isShared: boolean;
  isOwnedByMe: boolean;
  notificationsEnabled: boolean;
  deliveryCadence: string | null;
  filters: SavedSearchFilters | null;
  cleatusUrl: string | null;
  missingFromCleatus: boolean;
  canEdit: boolean;
  meta: PromptMeta;
};

export type PromptLibraryList = {
  items: PromptLibraryItem[];
  categories: SkillCategory[];
  canCreate: boolean;
};

export type SkillWriteBody = {
  title?: string;
  promptText?: string;
  categoryId?: string | null;
  isShared?: boolean;
  description?: string;
  tags?: string[];
};

export type SavedSearchWriteBody = {
  name?: string;
  filters?: SavedSearchFilters;
  emailAlerts?: boolean;
  description?: string;
  tags?: string[];
  minScore?: number | null;
};

export async function fetchSkills(): Promise<PromptLibraryList> {
  return getJson<PromptLibraryList>("/api/cleat/skills");
}

export async function createSkill(body: SkillWriteBody): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>("/api/cleat/skills", "POST", body);
}

export async function updateSkill(id: string, body: SkillWriteBody): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>(
    `/api/cleat/skills/${encodeURIComponent(id)}`,
    "PATCH",
    body,
  );
}

export async function deleteSkill(id: string): Promise<void> {
  await sendJson<unknown>(`/api/cleat/skills/${encodeURIComponent(id)}`, "DELETE");
}

export async function duplicateSkill(id: string): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>(
    `/api/cleat/skills/${encodeURIComponent(id)}/duplicate`,
    "POST",
  );
}

export async function fetchSavedSearches(): Promise<PromptLibraryList> {
  return getJson<PromptLibraryList>("/api/cleat/saved-searches");
}

export async function createSavedSearch(
  body: SavedSearchWriteBody,
): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>("/api/cleat/saved-searches", "POST", body);
}

export async function updateSavedSearch(
  id: string,
  body: SavedSearchWriteBody,
): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>(
    `/api/cleat/saved-searches/${encodeURIComponent(id)}`,
    "PATCH",
    body,
  );
}

export async function deleteSavedSearch(id: string): Promise<void> {
  await sendJson<unknown>(`/api/cleat/saved-searches/${encodeURIComponent(id)}`, "DELETE");
}

export async function duplicateSavedSearch(id: string): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>(
    `/api/cleat/saved-searches/${encodeURIComponent(id)}/duplicate`,
    "POST",
  );
}

export async function runSavedSearch(
  id: string,
  cursor?: string | null,
): Promise<RecommendationList> {
  const params = new URLSearchParams();
  if (cursor) {
    params.set("cursor", cursor);
  }
  const suffix = params.size > 0 ? `?${params.toString()}` : "";
  return getJson<RecommendationList>(
    `/api/cleat/saved-searches/${encodeURIComponent(id)}/run${suffix}`,
  );
}

export type TestBenchConfig = {
  enabled: boolean;
  workflowsEnabled: boolean;
  defaultVariationCount: number;
  maxVariationCount: number;
  canCreateSavedSearch: boolean;
  noticeTypes: string[];
};

export type TestBenchFilter = {
  query?: string | null;
  naicsCodes?: string | null;
  agencies?: string | null;
  states?: string | null;
  setAsides?: string | null;
  noticeType?: string | null;
  postedSince?: string | null;
  dueBefore?: string | null;
  minScore?: number | null;
  status?: string | null;
};

export type TestBenchVariation = {
  label: string;
  rationale?: string | null;
  filters: TestBenchFilter;
  warnings?: string[];
};

export type TestBenchProposeResponse = {
  requestText: string;
  variations: TestBenchVariation[];
  warnings: string[];
  provider?: string | null;
  model?: string | null;
};

export type TestBenchVariationResult = TestBenchVariation & {
  count: number;
  avgScore: number | null;
  medianScore: number | null;
  uniqueIds: string[];
  items: Opportunity[];
};

export type TestBenchCombinedHit = {
  opportunity: Opportunity;
  variationIndexes: number[];
  variationLabels: string[];
};

export type TestBenchRunResponse = {
  runId: number;
  variations: TestBenchVariationResult[];
  overlap: number[][];
  combined: TestBenchCombinedHit[];
  combinedCount: number;
};

export type TestBenchCredits = {
  usedCredits: number;
  totalCredits: number;
  remainingCredits: number;
  isOverLimit: boolean;
  enforcementEnabled: boolean;
};

export type TestBenchWorkflow = {
  id: string;
  name: string | null;
  status: string | null;
  triggerEvent: string | null;
  cleatusUrl: string | null;
};

export type TestBenchWorkflowRun = {
  id: string;
  workflowId: string | null;
  status: string;
  error: string | null;
  cleatusUrl: string | null;
  startedAt: string | null;
  completedAt: string | null;
};

export async function fetchTestBenchConfig(): Promise<TestBenchConfig | null> {
  try {
    return await getJson<TestBenchConfig>("/api/cleat/test-bench");
  } catch (err) {
    if (err instanceof CleatApiError && err.status === 404) {
      return null;
    }
    throw err;
  }
}

export async function proposeTestBench(
  requestText: string,
  count?: number,
): Promise<TestBenchProposeResponse> {
  return sendJson<TestBenchProposeResponse>("/api/cleat/test-bench/propose", "POST", {
    requestText,
    count,
  });
}

export async function runTestBench(
  requestText: string,
  variations: TestBenchVariation[],
): Promise<TestBenchRunResponse> {
  return sendJson<TestBenchRunResponse>("/api/cleat/test-bench/run", "POST", {
    requestText,
    variations,
  });
}

export async function saveTestBenchSearch(body: SavedSearchWriteBody): Promise<PromptLibraryItem> {
  return sendJson<PromptLibraryItem>("/api/cleat/test-bench/save-search", "POST", body);
}

export async function fetchTestBenchCredits(): Promise<TestBenchCredits> {
  return getJson<TestBenchCredits>("/api/cleat/test-bench/credits");
}

export async function fetchTestBenchWorkflows(): Promise<TestBenchWorkflow[]> {
  return getJson<TestBenchWorkflow[]>("/api/cleat/test-bench/workflows");
}

export async function runTestBenchWorkflow(
  workflowId: string,
  opportunityId: string,
): Promise<TestBenchWorkflowRun> {
  return sendJson<TestBenchWorkflowRun>(
    `/api/cleat/test-bench/workflows/${encodeURIComponent(workflowId)}/run`,
    "POST",
    { opportunityId, confirm: true },
  );
}

export async function fetchOpportunity(id: string): Promise<Opportunity> {
  return getJson<Opportunity>(
    `/api/cleat/opportunities/${encodeURIComponent(id)}`,
  );
}

export type Pursuit = {
  id: string;
  opportunityId: string | null;
  title: string | null;
  agency: string | null;
  phase: string | null;
  columnTitle: string | null;
  archived: boolean;
  favorite: boolean | null;
  deadlineDate: string | null;
  postedDate: string | null;
  solicitationNumber: string | null;
  naics: string | null;
  setAside: string | null;
  summary: string | null;
  overview: string | null;
  description: string | null;
  assignee: string | null;
  outcome: string | null;
  createdAt: string | null;
  lastActivityAt: string | null;
  lastActivityAvailable: boolean;
  cleatusUrl: string | null;
  sourceUrl: string | null;
};

export type PipelineItem = {
  pursuit: Pursuit;
  needsCloseOut: boolean;
  closeOutReasons: string[];
  closeout: Closeout | null;
};

export type PipelineDashboard = {
  items: PipelineItem[];
  needsCloseOut: PipelineItem[];
  retryCleatus: PipelineItem[];
  counts: {
    triage: number;
    preparing: number;
    submitted: number;
    won: number;
    lost: number;
    archived: number;
    other: number;
    total: number;
  };
  lastActivityFieldFound: boolean;
  assigneeFieldFound: boolean;
};

export async function fetchPipeline(): Promise<PipelineDashboard> {
  return getJson<PipelineDashboard>("/api/cleat/pipeline");
}

export async function closeOutPursuit(
  pursuitId: string,
  body: { outcome: string; reasonCode?: string; note?: string; opportunityId?: string },
): Promise<CloseoutResponse> {
  const auth = await getApiAuthHeaders();
  const response = await fetch(
    `/api/cleat/pursuits/${encodeURIComponent(pursuitId)}/close-out`,
    {
      method: "POST",
      headers: {
        ...auth,
        "Content-Type": "application/json",
      },
      body: JSON.stringify(body),
    },
  );
  const parsed = (await readBody(response)) as CloseoutResponse | CleatErrorBody | null;
  if (!response.ok) {
    if (parsed && typeof parsed === "object" && "closeout" in parsed && parsed.closeout) {
      throw new CloseoutSyncError(response.status, parsed as CloseoutResponse);
    }
    throw new CleatApiError(response.status, parsed as CleatErrorBody);
  }
  return parsed as CloseoutResponse;
}

async function getJson<T>(url: string): Promise<T> {
  const auth = await getApiAuthHeaders();
  const response = await fetch(url, { headers: auth });
  const body = await readBody(response);

  if (!response.ok) {
    throw new CleatApiError(response.status, body as CleatErrorBody);
  }

  return body as T;
}

async function sendJson<T>(url: string, method: string, body?: unknown): Promise<T> {
  const auth = await getApiAuthHeaders();
  const response = await fetch(url, {
    method,
    headers: {
      ...auth,
      ...(body === undefined ? {} : { "Content-Type": "application/json" }),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 204) {
    return undefined as T;
  }
  const parsed = await readBody(response);
  if (!response.ok) {
    throw new CleatApiError(response.status, parsed as CleatErrorBody);
  }
  return parsed as T;
}

async function readBody(response: Response): Promise<unknown> {
  const text = await response.text();
  if (!text) {
    return null;
  }

  try {
    return JSON.parse(text) as unknown;
  } catch {
    return { message: text };
  }
}
