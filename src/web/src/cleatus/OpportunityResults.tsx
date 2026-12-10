import { useState } from "react";
import { ExternalLinkIcon } from "lucide-react";

import { Alert, AlertDescription } from "@/components/ui/alert";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import {
  Sheet,
  SheetContent,
  SheetHeader,
  SheetTitle,
} from "@/components/ui/sheet";
import { Spinner } from "@/components/ui/spinner";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import {
  CleatApiError,
  fetchOpportunity,
  type Opportunity,
} from "./api/cleat";

export function OpportunityResults({
  items,
  hasMore,
  loadingMore,
  onLoadMore,
  emptyLabel,
}: {
  items: Opportunity[];
  hasMore: boolean;
  loadingMore?: boolean;
  onLoadMore?: () => void;
  emptyLabel: string;
}) {
  const [selected, setSelected] = useState<Opportunity | null>(null);
  const [detailError, setDetailError] = useState<string | null>(null);
  const [detailLoading, setDetailLoading] = useState(false);

  async function openDetail(row: Opportunity) {
    setSelected(row);
    setDetailError(null);
    setDetailLoading(true);
    try {
      const detail = await fetchOpportunity(row.id);
      setSelected((current) =>
        current?.id === row.id ? { ...current, ...detail } : current,
      );
    } catch (err) {
      const message =
        err instanceof CleatApiError
          ? err.message
          : "Could not load opportunity detail from CLEATUS.";
      setDetailError(message);
    } finally {
      setDetailLoading(false);
    }
  }

  if (items.length === 0) {
    return (
      <Alert>
        <AlertDescription>{emptyLabel}</AlertDescription>
      </Alert>
    );
  }

  return (
    <>
      <div className="overflow-x-auto rounded-lg bg-card p-2 shadow-sm">
        <Table aria-label="Search results">
          <TableHeader>
            <TableRow>
              <TableHead>Title</TableHead>
              <TableHead>Agency</TableHead>
              <TableHead>Score</TableHead>
              <TableHead>Deadline</TableHead>
              <TableHead>NAICS / set-aside</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((item) => (
              <TableRow
                key={item.id}
                className="cursor-pointer"
                onClick={() => void openDetail(item)}
              >
                <TableCell>
                  <div className="grid gap-0.5">
                    <span>{item.title ?? "Untitled opportunity"}</span>
                    {item.solicitationNumber && (
                      <span className="text-xs text-muted-foreground">
                        {item.solicitationNumber}
                      </span>
                    )}
                  </div>
                </TableCell>
                <TableCell>{item.agency ?? "—"}</TableCell>
                <TableCell>
                  {item.score == null ? (
                    "—"
                  ) : (
                    <Badge variant="secondary">{Math.round(item.score)}</Badge>
                  )}
                </TableCell>
                <TableCell>
                  <div className="grid gap-0.5">
                    <span>{formatDate(item.deadlineDate)}</span>
                    {item.postedDate && (
                      <span className="text-xs text-muted-foreground">
                        Posted {formatDate(item.postedDate)}
                      </span>
                    )}
                  </div>
                </TableCell>
                <TableCell>
                  <div className="grid gap-0.5">
                    <span>{item.naics ?? "—"}</span>
                    {item.setAside && (
                      <span className="text-xs text-muted-foreground">
                        {item.setAside}
                      </span>
                    )}
                  </div>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>

      {hasMore && onLoadMore && (
        <div>
          <Button
            type="button"
            variant="outline"
            disabled={loadingMore}
            onClick={onLoadMore}
          >
            {loadingMore ? "Loading..." : "Load more"}
          </Button>
        </div>
      )}

      <Sheet
        open={selected !== null}
        onOpenChange={(open) => {
          if (!open) setSelected(null);
        }}
      >
        <SheetContent side="right" className="w-full sm:max-w-lg">
          <SheetHeader>
            <SheetTitle>{selected?.title ?? "Opportunity"}</SheetTitle>
          </SheetHeader>
          {selected && (
            <div className="grid gap-3 overflow-y-auto px-4 pb-6">
              {detailLoading && <Spinner size="sm" label="Loading detail..." />}
              {detailError && (
                <Alert>
                  <AlertDescription>
                    Showing the list row only. {detailError}
                  </AlertDescription>
                </Alert>
              )}
              <DetailField label="Agency" value={selected.agency} />
              <DetailField label="Solicitation" value={selected.solicitationNumber} />
              <DetailField
                label="Score"
                value={selected.score == null ? null : String(Math.round(selected.score))}
              />
              <DetailField label="Posted" value={formatDate(selected.postedDate)} />
              <DetailField label="Deadline" value={formatDate(selected.deadlineDate)} />
              <DetailField label="NAICS" value={selected.naics} />
              <DetailField label="Set-aside" value={selected.setAside} />
              <DetailField label="Match reason" value={selected.matchReason} />
              <DetailField label="Summary" value={selected.summary} />
              <div className="mt-2 flex flex-wrap items-center gap-3">
                {selected.cleatusUrl && (
                  <Button
                    onClick={() =>
                      window.open(selected.cleatusUrl!, "_blank", "noopener,noreferrer")
                    }
                  >
                    <ExternalLinkIcon />
                    Open in CLEATUS
                  </Button>
                )}
              </div>
            </div>
          )}
        </SheetContent>
      </Sheet>
    </>
  );
}

function DetailField({ label, value }: { label: string; value: string | null | undefined }) {
  if (!value) {
    return null;
  }

  return (
    <div className="grid gap-1">
      <p className="text-xs tracking-wide text-muted-foreground uppercase">{label}</p>
      <p className="text-sm">{value}</p>
    </div>
  );
}

function formatDate(value: string | null | undefined): string {
  if (!value) {
    return "—";
  }

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }

  return date.toLocaleDateString(undefined, {
    year: "numeric",
    month: "short",
    day: "numeric",
  });
}
