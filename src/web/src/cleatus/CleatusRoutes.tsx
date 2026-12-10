import { BookOpenIcon, Building2Icon, FlaskConicalIcon, TrendingUpIcon } from "lucide-react";

import { RequireAuth } from "../multifamily-lbp/auth/RequireAuth";
import { CleatusChrome } from "./CleatusChrome";
import { OpportunitiesPage } from "./pages/OpportunitiesPage";
import { PipelinePage } from "./pages/PipelinePage";
import { PromptLibraryPage } from "./pages/PromptLibraryPage";
import { TestBenchPage } from "./pages/TestBenchPage";

export function CleatusOpportunitiesRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <CleatusChrome
        title="Bids"
        subtitle="CLEATUS-recommended SAM.gov and SLED bids"
        icon={<Building2Icon className="size-7" />}
      >
        <OpportunitiesPage />
      </CleatusChrome>
    </RequireAuth>
  );
}

export function CleatusPipelineRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <CleatusChrome
        title="Pipeline"
        subtitle="Pursued, won, and lost work — close-out reasons stay in the intranet"
        icon={<TrendingUpIcon className="size-7" />}
      >
        <PipelinePage />
      </CleatusChrome>
    </RequireAuth>
  );
}

export function CleatusTestBenchRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <CleatusChrome
        title="Prompt test bench"
        subtitle="Try capture phrasing against CLEATUS search — read-only, flag-gated"
        icon={<FlaskConicalIcon className="size-7" />}
      >
        <TestBenchPage />
      </CleatusChrome>
    </RequireAuth>
  );
}

export function CleatusPromptLibraryRoute(): React.JSX.Element {
  return (
    <RequireAuth>
      <CleatusChrome
        title="Prompt library"
        subtitle="Shared CLEATUS skills and saved searches, with local tags and run stats"
        icon={<BookOpenIcon className="size-7" />}
      >
        <PromptLibraryPage />
      </CleatusChrome>
    </RequireAuth>
  );
}
