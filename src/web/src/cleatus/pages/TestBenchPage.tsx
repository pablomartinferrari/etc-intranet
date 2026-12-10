import { useEffect, useState } from "react";
import { ExternalLinkIcon } from "lucide-react";

import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Spinner } from "@/components/ui/spinner";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { PageExplainer } from "../../sales/PageExplainer";
import { CleatusKeyBanner } from "../CleatusKeyBanner";
import {
  CleatApiError,
  fetchTestBenchConfig,
  fetchTestBenchCredits,
  fetchTestBenchWorkflows,
  proposeTestBench,
  runTestBench,
  runTestBenchWorkflow,
  saveTestBenchSearch,
  type Opportunity,
  type TestBenchCombinedHit,
  type TestBenchConfig,
  type TestBenchCredits,
  type TestBenchFilter,
  type TestBenchRunResponse,
  type TestBenchVariation,
  type TestBenchWorkflow,
  type TestBenchWorkflowRun,
} from "../api/cleat";

export function TestBenchPage() {
  const [config, setConfig] = useState<TestBenchConfig | null | undefined>(undefined);
  const [error, setError] = useState<CleatApiError | Error | null>(null);
  const [requestText, setRequestText] = useState(
    "Navy asbestos or lead work in FL and GA due in 60 days",
  );
  const [count, setCount] = useState(3);
  const [variations, setVariations] = useState<TestBenchVariation[]>([]);
  const [warnings, setWarnings] = useState<string[]>([]);
  const [proposing, setProposing] = useState(false);
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<TestBenchRunResponse | null>(null);
  const [saveIndex, setSaveIndex] = useState<number | null>(null);
  const [selected, setSelected] = useState<Opportunity | null>(null);
  const [credits, setCredits] = useState<TestBenchCredits | null>(null);
  const [workflows, setWorkflows] = useState<TestBenchWorkflow[]>([]);
  const [workflowId, setWorkflowId] = useState("");
  const [workflowRun, setWorkflowRun] = useState<TestBenchWorkflowRun | null>(null);
  const [confirmRun, setConfirmRun] = useState(false);

  useEffect(() => {
    let cancelled = false;
    void fetchTestBenchConfig()
      .then((value) => {
        if (!cancelled) {
          setConfig(value);
          if (value) {
            setCount(value.defaultVariationCount);
          }
        }
      })
      .catch((err) => {
        if (!cancelled) {
          setConfig(null);
          setError(err instanceof Error ? err : new Error("Unknown error"));
        }
      });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (!config?.workflowsEnabled) {
      return;
    }
    let cancelled = false;
    void Promise.all([fetchTestBenchCredits(), fetchTestBenchWorkflows()])
      .then(([credit, list]) => {
        if (!cancelled) {
          setCredits(credit);
          setWorkflows(list);
          setWorkflowId(list[0]?.id ?? "");
        }
      })
      .catch(() => {
        /* optional panel */
      });
    return () => {
      cancelled = true;
    };
  }, [config?.workflowsEnabled]);

  const missingKey = error instanceof CleatApiError && error.isMissingKey;
  const forbidden = error instanceof CleatApiError && error.isForbidden;
  const notFound = config === null && !error;

  async function onPropose() {
    setProposing(true);
    setError(null);
    setResult(null);
    try {
      const proposed = await proposeTestBench(requestText, count);
      setVariations(proposed.variations);
      setWarnings([
        ...(proposed.warnings ?? []),
        ...proposed.variations.flatMap((item) => item.warnings ?? []),
      ]);
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setProposing(false);
    }
  }

  async function onRun() {
    setRunning(true);
    setError(null);
    try {
      const ran = await runTestBench(requestText, variations);
      setResult(ran);
      setVariations(
        ran.variations.map((item) => ({
          label: item.label,
          rationale: item.rationale,
          filters: item.filters,
          warnings: item.warnings,
        })),
      );
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setRunning(false);
    }
  }

  async function onSave(index: number) {
    const variation = variations[index];
    if (!variation) {
      return;
    }
    setSaveIndex(index);
    setError(null);
    try {
      await saveTestBenchSearch({
        name: variation.label,
        filters: {
          query: variation.filters.query,
          naicsCodes: variation.filters.naicsCodes,
          agencies: variation.filters.agencies,
          states: variation.filters.states,
          setAsides: variation.filters.setAsides,
          noticeTypes: variation.filters.noticeType,
          postedSince: variation.filters.postedSince,
          dueBefore: variation.filters.dueBefore,
          status: variation.filters.status,
        },
        emailAlerts: false,
        description: variation.rationale ?? requestText,
        tags: ["test-bench"],
        minScore: variation.filters.minScore ?? null,
      });
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setSaveIndex(null);
    }
  }

  async function onWorkflow() {
    if (!selected || !workflowId) {
      return;
    }
    setConfirmRun(false);
    setError(null);
    try {
      const run = await runTestBenchWorkflow(workflowId, selected.id);
      setWorkflowRun(run);
      setCredits(await fetchTestBenchCredits());
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    }
  }

  if (config === undefined) {
    return (
      <main className="mx-auto grid w-full max-w-[1100px] gap-4 px-4 py-6">
        <Spinner label="Loading test bench..." />
      </main>
    );
  }

  if (!config || notFound || (error instanceof CleatApiError && error.status === 404)) {
    return (
      <main className="mx-auto grid w-full max-w-[1100px] gap-4 px-4 py-6">
        <Alert>
          <AlertTitle>Test bench is off</AlertTitle>
          <AlertDescription>
            This page is hidden until Sales__TestBench__Enabled is true. No LLM
            calls run while it is off.
          </AlertDescription>
        </Alert>
      </main>
    );
  }

  return (
    <main className="mx-auto grid w-full max-w-[1100px] gap-4 px-4 py-6 pb-24 md:px-5 md:py-8 md:pb-14">
      <PageExplainer title="Prompt test bench">
        <p>
          Type a plain-English capture request. The intranet LLM proposes a few
          CLEATUS search filter variations. You can edit them, run one page each
          (limit 50), and compare overlap. Read-only — nothing is added to Pipeline.
        </p>
        <p>
          CLEATUS recommendations themselves cannot be prompted. They are
          profile-driven; only min_score, include_expired, and exclude_pipeline
          apply on that list. This bench searches GET /v1/opportunities/search
          instead.
        </p>
      </PageExplainer>

      <CleatusKeyBanner />

      {forbidden && (
        <Alert>
          <AlertTitle>Sales access required</AlertTitle>
          <AlertDescription>
            Running the test bench needs Sales.Read when Sales__EnforceRoles is true.
          </AlertDescription>
        </Alert>
      )}

      {missingKey && (
        <Alert>
          <AlertTitle>Add Cleat__ApiKey</AlertTitle>
          <AlertDescription>{error.message}</AlertDescription>
        </Alert>
      )}

      {error && !missingKey && !forbidden && (
        <Alert variant="destructive">
          <AlertTitle>Test bench error</AlertTitle>
          <AlertDescription>{error.message}</AlertDescription>
        </Alert>
      )}

      <div className="grid gap-3 rounded-lg bg-card p-4 shadow-sm">
        <div className="grid gap-1.5">
          <Label htmlFor="bench-request">Capture request</Label>
          <Textarea
            id="bench-request"
            rows={3}
            value={requestText}
            onChange={(event) => setRequestText(event.target.value)}
            maxLength={2000}
          />
        </div>
        <div className="flex flex-wrap items-end gap-3">
          <div className="grid gap-1.5">
            <Label htmlFor="bench-count">Variations</Label>
            <Select
              value={String(count)}
              onValueChange={(value) => setCount(Number(value))}
            >
              <SelectTrigger id="bench-count">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Array.from(
                  { length: config.maxVariationCount },
                  (_, index) => index + 1,
                ).map((value) => (
                  <SelectItem key={value} value={String(value)}>
                    {value}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <Button type="button" onClick={() => void onPropose()} disabled={proposing}>
            {proposing ? "Proposing..." : "Propose filters"}
          </Button>
          <Button
            type="button"
            variant="outline"
            onClick={() => void onRun()}
            disabled={running || variations.length === 0}
          >
            {running ? "Running..." : "Run searches"}
          </Button>
        </div>
      </div>

      {warnings.length > 0 && (
        <Alert>
          <AlertTitle>Some filters were cleaned up</AlertTitle>
          <AlertDescription>
            <ul className="list-disc pl-4">
              {warnings.map((warning) => (
                <li key={warning}>{warning}</li>
              ))}
            </ul>
          </AlertDescription>
        </Alert>
      )}

      {variations.length > 0 && (
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
          {variations.map((variation, index) => (
            <VariationCard
              key={`${variation.label}-${index}`}
              index={index}
              variation={variation}
              noticeTypes={config.noticeTypes}
              canSave={config.canCreateSavedSearch}
              saving={saveIndex === index}
              stats={result?.variations[index]}
              onChange={(next) =>
                setVariations((current) =>
                  current.map((item, itemIndex) =>
                    itemIndex === index ? next : item,
                  ),
                )
              }
              onSave={() => void onSave(index)}
            />
          ))}
        </div>
      )}

      {result && (
        <section className="grid gap-4">
          <h2 className="text-base font-semibold">Comparison</h2>
          <OverlapTable labels={result.variations.map((item) => item.label)} overlap={result.overlap} />
          <div className="overflow-x-auto rounded-lg bg-card p-2 shadow-sm">
            <Table aria-label="Combined search results">
              <TableHeader>
                <TableRow>
                  <TableHead>Title</TableHead>
                  <TableHead>Score</TableHead>
                  <TableHead>Found by</TableHead>
                  <TableHead />
                </TableRow>
              </TableHeader>
              <TableBody>
                {result.combined.map((hit) => (
                  <CombinedRow
                    key={hit.opportunity.id}
                    hit={hit}
                    selected={selected?.id === hit.opportunity.id}
                    onSelect={() => setSelected(hit.opportunity)}
                  />
                ))}
              </TableBody>
            </Table>
          </div>
          <p className="text-sm text-muted-foreground">
            {result.combinedCount} unique opportunities across {result.variations.length}{" "}
            variations. Each row links to CLEATUS.
          </p>
        </section>
      )}

      {config.workflowsEnabled && (
        <section className="grid gap-3 rounded-lg bg-card p-4 shadow-sm">
          <h2 className="text-base font-semibold">Run CLEATUS workflow</h2>
          <p className="text-sm text-muted-foreground">
            Spends credits. Workflow runs return status only — open CLEATUS for
            the output. Select a result row first.
          </p>
          {credits && (
            <p className="text-sm">
              Credits remaining {credits.remainingCredits} of {credits.totalCredits}
              {credits.isOverLimit ? " (over limit)" : ""}.
            </p>
          )}
          <div className="flex flex-wrap gap-3">
            <Select value={workflowId} onValueChange={setWorkflowId}>
              <SelectTrigger className="min-w-56">
                <SelectValue placeholder="Choose a workflow" />
              </SelectTrigger>
              <SelectContent>
                {workflows.map((workflow) => (
                  <SelectItem key={workflow.id} value={workflow.id}>
                    {workflow.name ?? workflow.id}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <Button
              type="button"
              variant="outline"
              disabled={!selected || !workflowId}
              onClick={() => setConfirmRun(true)}
            >
              Run workflow
            </Button>
          </div>
          {selected && (
            <p className="text-sm text-muted-foreground">
              Selected: {selected.title ?? selected.id}
            </p>
          )}
          {workflowRun && (
            <Alert>
              <AlertTitle>Workflow {workflowRun.status}</AlertTitle>
              <AlertDescription>
                {workflowRun.error ?? "No output is returned on this API."}{" "}
                {workflowRun.cleatusUrl && (
                  <button
                    type="button"
                    className="underline"
                    onClick={() =>
                      window.open(workflowRun.cleatusUrl!, "_blank", "noopener,noreferrer")
                    }
                  >
                    Open in CLEATUS
                  </button>
                )}
              </AlertDescription>
            </Alert>
          )}
        </section>
      )}

      <AlertDialog open={confirmRun} onOpenChange={setConfirmRun}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Spend CLEATUS credits?</AlertDialogTitle>
            <AlertDialogDescription>
              This runs a CLEATUS workflow against {selected?.title ?? "the selected opportunity"}.
              Remaining credits: {credits?.remainingCredits ?? "unknown"}.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={() => void onWorkflow()}>
              Run workflow
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </main>
  );
}

function VariationCard({
  index,
  variation,
  noticeTypes,
  canSave,
  saving,
  stats,
  onChange,
  onSave,
}: {
  index: number;
  variation: TestBenchVariation;
  noticeTypes: string[];
  canSave: boolean;
  saving: boolean;
  stats?: { count: number; avgScore: number | null; medianScore: number | null; uniqueIds: string[] };
  onChange: (next: TestBenchVariation) => void;
  onSave: () => void;
}) {
  const filters = variation.filters;
  function setFilter(patch: Partial<TestBenchFilter>) {
    onChange({ ...variation, filters: { ...filters, ...patch } });
  }

  return (
    <div className="grid gap-2 rounded-lg bg-card p-3 shadow-sm">
      <Input
        value={variation.label}
        onChange={(event) => onChange({ ...variation, label: event.target.value })}
        aria-label={`Variation ${index + 1} label`}
      />
      <p className="text-xs text-muted-foreground">{variation.rationale}</p>
      <FilterField
        id={`v${index}-query`}
        label="Query"
        value={filters.query ?? ""}
        onChange={(value) => setFilter({ query: value })}
      />
      <FilterField
        id={`v${index}-naics`}
        label="NAICS"
        value={filters.naicsCodes ?? ""}
        onChange={(value) => setFilter({ naicsCodes: value })}
      />
      <FilterField
        id={`v${index}-agencies`}
        label="Agencies"
        value={filters.agencies ?? ""}
        onChange={(value) => setFilter({ agencies: value })}
      />
      <FilterField
        id={`v${index}-states`}
        label="States"
        value={filters.states ?? ""}
        onChange={(value) => setFilter({ states: value })}
      />
      <FilterField
        id={`v${index}-set-asides`}
        label="Set-asides"
        value={filters.setAsides ?? ""}
        onChange={(value) => setFilter({ setAsides: value })}
      />
      <div className="grid gap-1">
        <Label className="text-xs">Notice type</Label>
        <Select
          value={filters.noticeType || "any"}
          onValueChange={(value) =>
            setFilter({ noticeType: value === "any" ? "" : value })
          }
        >
          <SelectTrigger>
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value="any">Any</SelectItem>
            {noticeTypes.map((type) => (
              <SelectItem key={type} value={type}>
                {type}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
      <FilterField
        id={`v${index}-posted`}
        label="Posted since"
        value={filters.postedSince ?? ""}
        onChange={(value) => setFilter({ postedSince: value })}
      />
      <FilterField
        id={`v${index}-due`}
        label="Due before"
        value={filters.dueBefore ?? ""}
        onChange={(value) => setFilter({ dueBefore: value })}
      />
      <FilterField
        id={`v${index}-min-score`}
        label="Min score"
        value={filters.minScore == null ? "" : String(filters.minScore)}
        onChange={(value) =>
          setFilter({ minScore: value === "" ? null : Number(value) })
        }
      />
      <div className="grid gap-1">
        <Label className="text-xs" htmlFor={`v${index}-status`}>
          Status
        </Label>
        <Select
          value={filters.status || "any"}
          onValueChange={(value) =>
            setFilter({ status: value === "any" ? "" : value })
          }
        >
          <SelectTrigger id={`v${index}-status`}>
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value="any">Any</SelectItem>
            <SelectItem value="active">active</SelectItem>
          </SelectContent>
        </Select>
      </div>
      {stats && (
        <p className="text-xs text-muted-foreground">
          {stats.count} hits · avg {fmt(stats.avgScore)} · median {fmt(stats.medianScore)} ·{" "}
          {stats.uniqueIds.length} unique
        </p>
      )}
      {canSave && (
        <Button type="button" variant="outline" size="sm" disabled={saving} onClick={onSave}>
          {saving ? "Saving..." : "Save as shared saved search"}
        </Button>
      )}
    </div>
  );
}

function FilterField({
  id,
  label,
  value,
  onChange,
}: {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
}) {
  return (
    <div className="grid gap-1">
      <Label htmlFor={id} className="text-xs">
        {label}
      </Label>
      <Input id={id} value={value} onChange={(event) => onChange(event.target.value)} />
    </div>
  );
}

function OverlapTable({
  labels,
  overlap,
}: {
  labels: string[];
  overlap: number[][];
}) {
  return (
    <div className="overflow-x-auto rounded-lg bg-card p-2 shadow-sm">
      <Table aria-label="Overlap matrix">
        <TableHeader>
          <TableRow>
            <TableHead />
            {labels.map((label) => (
              <TableHead key={label}>{label}</TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {labels.map((label, row) => (
            <TableRow key={label}>
              <TableCell>{label}</TableCell>
              {labels.map((_, col) => (
                <TableCell key={`${row}-${col}`}>{overlap[row]?.[col] ?? 0}</TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  );
}

function CombinedRow({
  hit,
  selected,
  onSelect,
}: {
  hit: TestBenchCombinedHit;
  selected: boolean;
  onSelect: () => void;
}) {
  return (
    <TableRow
      className={selected ? "bg-muted" : "cursor-pointer"}
      onClick={onSelect}
    >
      <TableCell>
        <div className="grid gap-0.5">
          <span>{hit.opportunity.title ?? hit.opportunity.id}</span>
          <span className="text-xs text-muted-foreground">
            {hit.opportunity.agency ?? "—"}
          </span>
        </div>
      </TableCell>
      <TableCell>
        {hit.opportunity.score == null ? "—" : Math.round(hit.opportunity.score)}
      </TableCell>
      <TableCell>
        <div className="flex flex-wrap gap-1">
          {hit.variationLabels.map((label) => (
            <Badge key={label} variant="secondary">
              {label}
            </Badge>
          ))}
        </div>
      </TableCell>
      <TableCell>
        {hit.opportunity.cleatusUrl && (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={(event) => {
              event.stopPropagation();
              window.open(hit.opportunity.cleatusUrl!, "_blank", "noopener,noreferrer");
            }}
          >
            <ExternalLinkIcon />
            Open
          </Button>
        )}
      </TableCell>
    </TableRow>
  );
}

function fmt(value: number | null | undefined): string {
  return value == null ? "—" : String(Math.round(value));
}
