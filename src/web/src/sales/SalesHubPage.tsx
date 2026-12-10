import { BookOpenIcon, BriefcaseIcon, Building2Icon, ClipboardListIcon, InboxIcon, TrendingUpIcon } from "lucide-react";
import { Link as RouterLink } from "react-router-dom";

import { BrandBar, SignOutButton } from "@/components/brand-bar";
import { IntranetAppGrid, type IntranetApp } from "@/components/intranet-app-card";
import { PageBreadcrumb } from "@/components/page-breadcrumb";
import { Button } from "@/components/ui/button";
import { CleatusKeyBanner } from "../cleatus/CleatusKeyBanner";
import { RequireAuth } from "../multifamily-lbp/auth/RequireAuth";
import { PageExplainer } from "./PageExplainer";

const SALES_APPS: IntranetApp[] = [
  {
    to: "/opportunities",
    title: "Bids",
    description: "Recommended government bids.",
    Icon: Building2Icon,
    accent: "border-violet-500",
  },
  {
    to: "/pipeline",
    title: "Pipeline",
    description: "Pursued, won, lost, close-out.",
    Icon: TrendingUpIcon,
    accent: "border-green-500",
  },
  {
    to: "/sales/prompts",
    title: "Prompt library",
    description: "Shared skills and saved searches.",
    Icon: BookOpenIcon,
    accent: "border-amber-500",
  },
  {
    to: "/sales/audit",
    title: "Audit",
    description: "CLEATUS write log.",
    Icon: ClipboardListIcon,
    accent: "border-slate-500",
  },
];

function SalesHubPage() {
  return (
    <div className="flex min-h-svh flex-col bg-muted/40">
      <BrandBar actions={<SignOutButton outlineOnBlack />} />
      <div className="flex flex-col gap-3 border-b bg-background px-4 py-3 md:px-6 md:py-4">
        <PageBreadcrumb items={[{ label: "Home", to: "/" }, { label: "Sales" }]} />
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <BriefcaseIcon className="size-7" />
            <div>
              <h1 className="text-xl font-semibold tracking-tight md:text-2xl">Sales</h1>
              <p className="text-sm text-muted-foreground">Bids, pipeline, and prompt library.</p>
            </div>
          </div>
          <Button variant="outline" asChild>
            <RouterLink to="/requests">
              <InboxIcon />
              Requests
            </RouterLink>
          </Button>
        </div>
      </div>
      <main className="mx-auto flex w-full max-w-[960px] flex-1 flex-col gap-4 p-4 pb-24 md:p-6">
        <CleatusKeyBanner />
        <PageExplainer title="Sales">
          <p>
            This is the sales home. Pick Bids (recommended government opportunities
            from CLEATUS), Pipeline (deals ETC is pursuing, plus close-out), or
            Prompt library (shared skills and saved searches). Add a request from
            Feature Requests on Home so it can cover Chat, Lead, Sales, General,
            or another topic.
          </p>
        </PageExplainer>
        <IntranetAppGrid apps={SALES_APPS} />
      </main>
    </div>
  );
}

export function SalesHubRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <SalesHubPage />
    </RequireAuth>
  );
}
