import { useEffect, useState } from "react";
import { ClipboardListIcon } from "lucide-react";

import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Spinner } from "@/components/ui/spinner";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { BrandBar, SignOutButton } from "@/components/brand-bar";
import { PageBreadcrumb } from "@/components/page-breadcrumb";
import { RequireAuth } from "../multifamily-lbp/auth/RequireAuth";
import {
  CleatApiError,
  fetchSalesAudit,
  type SalesAuditEntry,
} from "../cleatus/api/cleat";
import { PageExplainer } from "./PageExplainer";

function SalesAuditPage() {
  const [items, setItems] = useState<SalesAuditEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<CleatApiError | Error | null>(null);

  useEffect(() => {
    let cancelled = false;
    async function load() {
      setLoading(true);
      setError(null);
      try {
        const result = await fetchSalesAudit(100);
        if (!cancelled) {
          setItems(result.items ?? []);
        }
      } catch (err) {
        if (!cancelled) {
          setError(err instanceof Error ? err : new Error("Unknown error"));
        }
      } finally {
        if (!cancelled) {
          setLoading(false);
        }
      }
    }
    void load();
    return () => {
      cancelled = true;
    };
  }, []);

  const forbidden = error instanceof CleatApiError && error.isForbidden;

  return (
    <div className="flex min-h-svh flex-col bg-muted/40">
      <BrandBar actions={<SignOutButton outlineOnBlack />} />
      <div className="flex flex-col gap-3 border-b bg-background px-4 py-3 md:px-6 md:py-4">
        <PageBreadcrumb
          items={[
            { label: "Home", to: "/" },
            { label: "Sales", to: "/sales" },
            { label: "Audit" },
          ]}
        />
        <div className="flex items-center gap-3">
          <ClipboardListIcon className="size-7" />
          <div>
            <h1 className="text-xl font-semibold tracking-tight md:text-2xl">
              Sales audit
            </h1>
            <p className="text-sm text-muted-foreground">
              CLEATUS write history from this intranet.
            </p>
          </div>
        </div>
      </div>
      <main className="mx-auto flex w-full max-w-[1100px] flex-1 flex-col gap-4 p-4 pb-24 md:p-6">
        <PageExplainer title="Audit">
          <p>
            Each CLEATUS write (today: pursuit close-out) is logged with who
            did it, the entity, a short payload summary, and success or
            failure. When Sales__EnforceRoles is true this page needs
            Sales.Write.
          </p>
        </PageExplainer>
        {loading && <Spinner label="Loading audit log..." />}
        {forbidden && (
          <Alert>
            <AlertTitle>Sales.Write required</AlertTitle>
            <AlertDescription>
              The audit list is limited to Sales.Write when role enforcement is
              on.
            </AlertDescription>
          </Alert>
        )}
        {error && !forbidden && (
          <Alert variant="destructive">
            <AlertTitle>Could not load audit log</AlertTitle>
            <AlertDescription>{error.message}</AlertDescription>
          </Alert>
        )}
        {!loading && !error && items.length === 0 && (
          <Alert>
            <AlertTitle>No writes yet</AlertTitle>
            <AlertDescription>
              Close-out a pursuit to see the first audit row.
            </AlertDescription>
          </Alert>
        )}
        {!loading && items.length > 0 && (
          <div className="overflow-x-auto rounded-lg bg-card p-2 shadow-sm">
            <Table aria-label="Sales audit log">
              <TableHeader>
                <TableRow>
                  <TableHead>When</TableHead>
                  <TableHead>Who</TableHead>
                  <TableHead>Action</TableHead>
                  <TableHead>Entity</TableHead>
                  <TableHead>Result</TableHead>
                  <TableHead>Summary</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id}>
                    <TableCell>{formatWhen(row.timestamp)}</TableCell>
                    <TableCell>
                      {row.userName || row.userEmail || row.userId || "—"}
                    </TableCell>
                    <TableCell>{row.action}</TableCell>
                    <TableCell>
                      {row.entityType} {row.entityId}
                    </TableCell>
                    <TableCell>{row.success ? "Success" : "Failed"}</TableCell>
                    <TableCell>{row.payloadSummary ?? "—"}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        )}
      </main>
    </div>
  );
}

function formatWhen(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }
  return date.toLocaleString();
}

export function SalesAuditRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <SalesAuditPage />
    </RequireAuth>
  );
}
