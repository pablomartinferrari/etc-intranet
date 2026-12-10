import { useEffect, useMemo, useState } from "react";
import { ExternalLinkIcon, MoreHorizontalIcon, PlusIcon } from "lucide-react";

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
import { Checkbox } from "@/components/ui/checkbox";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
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
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { Textarea } from "@/components/ui/textarea";
import { PageExplainer } from "../../sales/PageExplainer";
import { OpportunityResults } from "../OpportunityResults";
import { CleatusKeyBanner } from "../CleatusKeyBanner";
import {
  CleatApiError,
  createSavedSearch,
  createSkill,
  deleteSavedSearch,
  deleteSkill,
  duplicateSavedSearch,
  duplicateSkill,
  fetchSavedSearches,
  fetchSkills,
  runSavedSearch,
  updateSavedSearch,
  updateSkill,
  type Opportunity,
  type PromptLibraryItem,
  type PromptLibraryList,
  type SavedSearchFilters,
  type SkillCategory,
} from "../api/cleat";

type TabId = "skills" | "searches";

export function PromptLibraryPage() {
  const [tab, setTab] = useState<TabId>("skills");
  const [skills, setSkills] = useState<PromptLibraryList | null>(null);
  const [searches, setSearches] = useState<PromptLibraryList | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<CleatApiError | Error | null>(null);
  const [search, setSearch] = useState("");
  const [tagFilter, setTagFilter] = useState("all");
  const [editor, setEditor] = useState<EditorState | null>(null);
  const [pendingDelete, setPendingDelete] = useState<PromptLibraryItem | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [run, setRun] = useState<RunState | null>(null);

  async function reload(which: TabId = tab) {
    setLoading(true);
    setError(null);
    try {
      if (which === "skills") {
        setSkills(await fetchSkills());
      } else {
        setSearches(await fetchSavedSearches());
      }
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    void reload(tab);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tab]);

  const list = tab === "skills" ? skills : searches;
  const items = list?.items ?? [];
  const tags = useMemo(() => uniqueTags(items), [items]);
  const query = search.trim().toLowerCase();
  const filtered = items.filter((item) => {
    if (tagFilter !== "all" && !(item.meta.tags ?? []).includes(tagFilter)) {
      return false;
    }
    if (!query) {
      return true;
    }
    const haystack = [
      item.title,
      item.promptText,
      item.meta.description,
      item.filters?.query,
      ...(item.meta.tags ?? []),
    ]
      .filter((value): value is string => Boolean(value))
      .join(" ")
      .toLowerCase();
    return haystack.includes(query);
  });

  const missingKey = error instanceof CleatApiError && error.isMissingKey;
  const expiredKey = error instanceof CleatApiError && error.isExpiredKey;
  const forbidden = error instanceof CleatApiError && error.isForbidden;
  const upstream = error && !missingKey && !expiredKey && !forbidden;

  async function onSave() {
    if (!editor) {
      return;
    }
    setBusyId(editor.item?.id ?? "new");
    setError(null);
    try {
      if (editor.kind === "skill") {
        const body = {
          title: editor.title,
          promptText: editor.promptText,
          categoryId: editor.categoryId || null,
          isShared: editor.isShared,
          description: editor.description,
          tags: parseTags(editor.tags),
        };
        if (editor.item) {
          await updateSkill(editor.item.id, body);
        } else {
          await createSkill(body);
        }
      } else {
        const body = {
          name: editor.title,
          filters: editor.filters,
          emailAlerts: editor.emailAlerts,
          description: editor.description,
          tags: parseTags(editor.tags),
          minScore: editor.minScore === "" ? null : Number(editor.minScore),
        };
        if (editor.item) {
          await updateSavedSearch(editor.item.id, body);
        } else {
          await createSavedSearch(body);
        }
      }
      setEditor(null);
      await reload(tab);
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setBusyId(null);
    }
  }

  async function onDuplicate(item: PromptLibraryItem) {
    setBusyId(item.id);
    setError(null);
    try {
      if (item.type === "skill") {
        await duplicateSkill(item.id);
      } else {
        await duplicateSavedSearch(item.id);
      }
      await reload(tab);
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setBusyId(null);
    }
  }

  async function onDelete() {
    if (!pendingDelete) {
      return;
    }
    setBusyId(pendingDelete.id);
    setError(null);
    try {
      if (pendingDelete.type === "skill") {
        await deleteSkill(pendingDelete.id);
      } else {
        await deleteSavedSearch(pendingDelete.id);
      }
      setPendingDelete(null);
      await reload(tab);
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setBusyId(null);
    }
  }

  async function onRun(item: PromptLibraryItem, cursor?: string | null) {
    setBusyId(item.id);
    setError(null);
    try {
      const result = await runSavedSearch(item.id, cursor);
      setRun((current) => {
        const previous =
          current?.id === item.id && cursor ? current.items : [];
        const seen = new Set(previous.map((row) => row.id));
        const extra = (result.items ?? []).filter((row) => !seen.has(row.id));
        return {
          id: item.id,
          title: item.title ?? item.id,
          items: [...previous, ...extra],
          hasMore: Boolean(result.hasMore && result.nextCursor),
          nextCursor: result.nextCursor ?? null,
        };
      });
      await reload("searches");
    } catch (err) {
      setError(err instanceof Error ? err : new Error("Unknown error"));
    } finally {
      setBusyId(null);
    }
  }

  return (
    <main className="mx-auto grid w-full max-w-[1100px] gap-4 px-4 py-6 pb-24 md:px-5 md:py-8 md:pb-14">
      <PageExplainer title="Prompt library">
        <p>
          Shared CLEATUS skills and saved searches. Prompt text and filters live
          in CLEATUS; tags, description, min score, and run stats stay here.
        </p>
        <p>
          Create, edit, duplicate, or delete when you own the item or have
          Sales.Write (any signed-in user while role enforcement is off). Run a
          saved search to preview matching bids.
        </p>
      </PageExplainer>

      <CleatusKeyBanner />

      {expiredKey && (
        <Alert variant="destructive">
          <AlertTitle>CLEATUS API key expired</AlertTitle>
          <AlertDescription>
            CLEATUS API key expired, renew in CLEATUS and update Key Vault.
          </AlertDescription>
        </Alert>
      )}

      {forbidden && (
        <Alert>
          <AlertTitle>Sales access required</AlertTitle>
          <AlertDescription>
            This page needs Sales.Read or Sales.Write when Sales__EnforceRoles is
            true. Owners with Read can still edit their own prompts.
          </AlertDescription>
        </Alert>
      )}

      {missingKey && (
        <Alert>
          <AlertTitle>Add Cleat__ApiKey</AlertTitle>
          <AlertDescription>
            {error.message} The library lists CLEATUS skills and saved searches;
            set the key, then refresh.
          </AlertDescription>
        </Alert>
      )}

      {upstream && (
        <Alert variant="destructive">
          <AlertTitle>Could not load the prompt library</AlertTitle>
          <AlertDescription>{error.message}</AlertDescription>
        </Alert>
      )}

      <Tabs
        value={tab}
        onValueChange={(value) => {
          setTab(value as TabId);
          setSearch("");
          setTagFilter("all");
          setRun(null);
        }}
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <TabsList>
            <TabsTrigger value="skills">Skills</TabsTrigger>
            <TabsTrigger value="searches">Saved searches</TabsTrigger>
          </TabsList>
          {list?.canCreate && (
            <Button
              type="button"
              onClick={() =>
                setEditor(emptyEditor(tab, skills?.categories ?? []))
              }
            >
              <PlusIcon />
              {tab === "skills" ? "New skill" : "New saved search"}
            </Button>
          )}
        </div>

        <div className="grid gap-3 sm:grid-cols-2">
          <div className="grid gap-1.5">
            <Label htmlFor="prompt-search">Search</Label>
            <Input
              id="prompt-search"
              value={search}
              onChange={(event) => setSearch(event.target.value)}
              placeholder="Title, tags, or text"
            />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="prompt-tag">Tag</Label>
            <Select value={tagFilter} onValueChange={setTagFilter}>
              <SelectTrigger id="prompt-tag">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="all">All tags</SelectItem>
                {tags.map((tag) => (
                  <SelectItem key={tag} value={tag}>
                    {tag}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
        </div>

        {loading && <Spinner label="Loading prompt library..." />}

        <TabsContent value="skills">
          <PromptTable
            items={filtered}
            kind="skill"
            busyId={busyId}
            canCreate={Boolean(list?.canCreate)}
            onEdit={(item) => setEditor(skillEditor(item, skills?.categories ?? []))}
            onDuplicate={onDuplicate}
            onDelete={setPendingDelete}
          />
        </TabsContent>
        <TabsContent value="searches">
          <PromptTable
            items={filtered}
            kind="saved_search"
            busyId={busyId}
            canCreate={Boolean(list?.canCreate)}
            onEdit={(item) => setEditor(searchEditor(item))}
            onDuplicate={onDuplicate}
            onDelete={setPendingDelete}
            onRun={(item) => void onRun(item)}
          />
        </TabsContent>
      </Tabs>

      {run && (
        <section className="grid gap-3">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 className="text-base font-semibold">
              Results for {run.title}
            </h2>
            <Button type="button" variant="ghost" onClick={() => setRun(null)}>
              Close results
            </Button>
          </div>
          <OpportunityResults
            items={run.items}
            hasMore={run.hasMore}
            loadingMore={busyId === run.id}
            onLoadMore={() => {
              const item = searches?.items.find((row) => row.id === run.id);
              if (item) {
                void onRun(item, run.nextCursor);
              }
            }}
            emptyLabel="No opportunities matched this saved search at the local min score."
          />
        </section>
      )}

      <EditorSheet
        editor={editor}
        categories={skills?.categories ?? []}
        busy={busyId !== null}
        onChange={setEditor}
        onClose={() => setEditor(null)}
        onSave={() => void onSave()}
      />

      <AlertDialog
        open={pendingDelete !== null}
        onOpenChange={(open) => {
          if (!open) setPendingDelete(null);
        }}
      >
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Delete this prompt?</AlertDialogTitle>
            <AlertDialogDescription>
              {pendingDelete?.missingFromCleatus
                ? "CLEATUS already deleted it. This removes the local metadata only."
                : "This deletes it in CLEATUS and drops local tags and stats."}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              onClick={() => void onDelete()}
            >
              Delete
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </main>
  );
}

function PromptTable({
  items,
  kind,
  busyId,
  canCreate,
  onEdit,
  onDuplicate,
  onDelete,
  onRun,
}: {
  items: PromptLibraryItem[];
  kind: "skill" | "saved_search";
  busyId: string | null;
  canCreate: boolean;
  onEdit: (item: PromptLibraryItem) => void;
  onDuplicate: (item: PromptLibraryItem) => void;
  onDelete: (item: PromptLibraryItem) => void;
  onRun?: (item: PromptLibraryItem) => void;
}) {
  if (items.length === 0) {
    return (
      <Alert>
        <AlertTitle>Nothing here yet</AlertTitle>
        <AlertDescription>
          {kind === "skill"
            ? "No skills match these filters. Create one, or clear search."
            : "No saved searches match these filters. Create one, or clear search."}
        </AlertDescription>
      </Alert>
    );
  }

  return (
    <div className="overflow-x-auto rounded-lg bg-card p-2 shadow-sm">
      <Table aria-label={kind === "skill" ? "Skills" : "Saved searches"}>
        <TableHeader>
          <TableRow>
            <TableHead>Name</TableHead>
            <TableHead>Tags</TableHead>
            <TableHead>{kind === "skill" ? "Shared" : "Alerts"}</TableHead>
            <TableHead>Usage</TableHead>
            <TableHead className="w-[1%]" />
          </TableRow>
        </TableHeader>
        <TableBody>
          {items.map((item) => (
            <TableRow key={item.id}>
              <TableCell>
                <div className="grid gap-0.5">
                  <span>{item.title ?? item.id}</span>
                  {item.meta.description && (
                    <span className="text-xs text-muted-foreground">
                      {item.meta.description}
                    </span>
                  )}
                  {item.missingFromCleatus && (
                    <Badge variant="destructive">Missing in CLEATUS</Badge>
                  )}
                </div>
              </TableCell>
              <TableCell>
                <div className="flex flex-wrap gap-1">
                  {(item.meta.tags ?? []).length === 0
                    ? "—"
                    : item.meta.tags.map((tag) => (
                        <Badge key={tag} variant="secondary">
                          {tag}
                        </Badge>
                      ))}
                </div>
              </TableCell>
              <TableCell>
                {kind === "skill"
                  ? item.isShared
                    ? "Shared"
                    : "Private"
                  : item.notificationsEnabled
                    ? item.deliveryCadence ?? "On"
                    : "Off"}
              </TableCell>
              <TableCell>
                {kind === "saved_search" ? (
                  <div className="grid text-xs text-muted-foreground">
                    <span>{item.meta.runCount} runs</span>
                    {item.meta.lastResultCount != null && (
                      <span>
                        Last {item.meta.lastResultCount}
                        {item.meta.lastAvgScore != null
                          ? ` · avg ${Math.round(item.meta.lastAvgScore)}`
                          : ""}
                      </span>
                    )}
                    {item.meta.minScore != null && (
                      <span>Min score {item.meta.minScore}</span>
                    )}
                  </div>
                ) : (
                  <span className="text-xs text-muted-foreground">
                    {item.meta.updatedByName ?? item.meta.createdByName ?? "—"}
                  </span>
                )}
              </TableCell>
              <TableCell>
                <DropdownMenu>
                  <DropdownMenuTrigger asChild>
                    <Button
                      type="button"
                      variant="ghost"
                      size="icon"
                      disabled={busyId === item.id}
                      aria-label={`Actions for ${item.title ?? item.id}`}
                    >
                      <MoreHorizontalIcon />
                    </Button>
                  </DropdownMenuTrigger>
                  <DropdownMenuContent align="end">
                    {onRun && !item.missingFromCleatus && (
                      <DropdownMenuItem onClick={() => onRun(item)}>
                        Run search
                      </DropdownMenuItem>
                    )}
                    {item.canEdit && !item.missingFromCleatus && (
                      <DropdownMenuItem onClick={() => onEdit(item)}>
                        Edit
                      </DropdownMenuItem>
                    )}
                    {canCreate && !item.missingFromCleatus && (
                      <DropdownMenuItem onClick={() => onDuplicate(item)}>
                        Duplicate
                      </DropdownMenuItem>
                    )}
                    {item.cleatusUrl && (
                      <DropdownMenuItem
                        onClick={() =>
                          window.open(item.cleatusUrl!, "_blank", "noopener,noreferrer")
                        }
                      >
                        <ExternalLinkIcon />
                        Open in CLEATUS
                      </DropdownMenuItem>
                    )}
                    {item.canEdit && (
                      <>
                        <DropdownMenuSeparator />
                        <DropdownMenuItem
                          variant="destructive"
                          onClick={() => onDelete(item)}
                        >
                          Delete
                        </DropdownMenuItem>
                      </>
                    )}
                  </DropdownMenuContent>
                </DropdownMenu>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </div>
  );
}

type EditorState = {
  kind: "skill" | "saved_search";
  item: PromptLibraryItem | null;
  title: string;
  promptText: string;
  categoryId: string;
  isShared: boolean;
  description: string;
  tags: string;
  filters: SavedSearchFilters;
  emailAlerts: boolean;
  minScore: string;
};

type RunState = {
  id: string;
  title: string;
  items: Opportunity[];
  hasMore: boolean;
  nextCursor: string | null;
};

function emptyEditor(tab: TabId, _categories: SkillCategory[]): EditorState {
  return {
    kind: tab === "skills" ? "skill" : "saved_search",
    item: null,
    title: "",
    promptText: "",
    categoryId: "",
    isShared: true,
    description: "",
    tags: "",
    filters: {},
    emailAlerts: false,
    minScore: "",
  };
}

function skillEditor(item: PromptLibraryItem, _categories: SkillCategory[]): EditorState {
  return {
    ...emptyEditor("skills", _categories),
    item,
    title: item.title ?? "",
    promptText: item.promptText ?? "",
    categoryId: item.categoryId ?? "",
    isShared: item.isShared,
    description: item.meta.description ?? "",
    tags: (item.meta.tags ?? []).join(", "),
  };
}

function searchEditor(item: PromptLibraryItem): EditorState {
  return {
    ...emptyEditor("searches", []),
    item,
    title: item.title ?? "",
    description: item.meta.description ?? "",
    tags: (item.meta.tags ?? []).join(", "),
    filters: item.filters ?? {},
    emailAlerts: item.notificationsEnabled,
    minScore: item.meta.minScore == null ? "" : String(item.meta.minScore),
  };
}

function EditorSheet({
  editor,
  categories,
  busy,
  onChange,
  onClose,
  onSave,
}: {
  editor: EditorState | null;
  categories: SkillCategory[];
  busy: boolean;
  onChange: (next: EditorState) => void;
  onClose: () => void;
  onSave: () => void;
}) {
  return (
    <Sheet
      open={editor !== null}
      onOpenChange={(open) => {
        if (!open) onClose();
      }}
    >
      <SheetContent side="right" className="w-full overflow-y-auto sm:max-w-lg">
        <SheetHeader>
          <SheetTitle>
            {editor?.item
              ? editor.kind === "skill"
                ? "Edit skill"
                : "Edit saved search"
              : editor?.kind === "skill"
                ? "New skill"
                : "New saved search"}
          </SheetTitle>
        </SheetHeader>
        {editor && (
          <form
            className="grid gap-3 px-4 pb-6"
            onSubmit={(event) => {
              event.preventDefault();
              onSave();
            }}
          >
            <Field label="Name" htmlFor="prompt-title">
              <Input
                id="prompt-title"
                value={editor.title}
                onChange={(event) =>
                  onChange({ ...editor, title: event.target.value })
                }
                required
                maxLength={editor.kind === "skill" ? 255 : 120}
              />
            </Field>
            {editor.kind === "skill" ? (
              <>
                <Field label="Prompt text" htmlFor="prompt-text">
                  <Textarea
                    id="prompt-text"
                    value={editor.promptText}
                    onChange={(event) =>
                      onChange({ ...editor, promptText: event.target.value })
                    }
                    required
                    maxLength={50_000}
                    rows={8}
                  />
                </Field>
                {categories.length > 0 && (
                  <Field label="Category" htmlFor="prompt-category">
                    <Select
                      value={editor.categoryId || "none"}
                      onValueChange={(value) =>
                        onChange({
                          ...editor,
                          categoryId: value === "none" ? "" : value,
                        })
                      }
                    >
                      <SelectTrigger id="prompt-category">
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        <SelectItem value="none">No category</SelectItem>
                        {categories.map((category) => (
                          <SelectItem key={category.id} value={category.id}>
                            {category.name}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  </Field>
                )}
                <label className="flex items-center gap-2 text-sm">
                  <Checkbox
                    checked={editor.isShared}
                    onCheckedChange={(checked) =>
                      onChange({ ...editor, isShared: Boolean(checked) })
                    }
                  />
                  Shared with the team
                </label>
              </>
            ) : (
              <>
                <Field label="Query" htmlFor="search-query">
                  <Input
                    id="search-query"
                    value={editor.filters.query ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: { ...editor.filters, query: event.target.value },
                      })
                    }
                  />
                </Field>
                <Field label="NAICS codes" htmlFor="search-naics">
                  <Input
                    id="search-naics"
                    value={editor.filters.naicsCodes ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: {
                          ...editor.filters,
                          naicsCodes: event.target.value,
                        },
                      })
                    }
                    placeholder="541620,541330"
                  />
                </Field>
                <Field label="Agencies" htmlFor="search-agencies">
                  <Input
                    id="search-agencies"
                    value={editor.filters.agencies ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: {
                          ...editor.filters,
                          agencies: event.target.value,
                        },
                      })
                    }
                  />
                </Field>
                <Field label="States" htmlFor="search-states">
                  <Input
                    id="search-states"
                    value={editor.filters.states ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: { ...editor.filters, states: event.target.value },
                      })
                    }
                    placeholder="MS,LA"
                  />
                </Field>
                <Field label="Set-asides" htmlFor="search-set-asides">
                  <Input
                    id="search-set-asides"
                    value={editor.filters.setAsides ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: {
                          ...editor.filters,
                          setAsides: event.target.value,
                        },
                      })
                    }
                  />
                </Field>
                <Field label="Notice types" htmlFor="search-notice">
                  <Input
                    id="search-notice"
                    value={editor.filters.noticeTypes ?? ""}
                    onChange={(event) =>
                      onChange({
                        ...editor,
                        filters: {
                          ...editor.filters,
                          noticeTypes: event.target.value,
                        },
                      })
                    }
                  />
                </Field>
                <Field label="Min score (intranet only)" htmlFor="search-min-score">
                  <Input
                    id="search-min-score"
                    type="number"
                    min={0}
                    max={100}
                    value={editor.minScore}
                    onChange={(event) =>
                      onChange({ ...editor, minScore: event.target.value })
                    }
                    placeholder="Not stored in CLEATUS"
                  />
                </Field>
                <label className="flex items-center gap-2 text-sm">
                  <Checkbox
                    checked={editor.emailAlerts}
                    onCheckedChange={(checked) =>
                      onChange({ ...editor, emailAlerts: Boolean(checked) })
                    }
                  />
                  Email me alerts
                </label>
                <p className="text-xs text-muted-foreground">
                  CLEATUS turns daily email alerts on unless we send
                  notifications_enabled=false. Leave this unchecked unless you
                  want those emails.
                </p>
              </>
            )}
            <Field label="Description" htmlFor="prompt-description">
              <Textarea
                id="prompt-description"
                value={editor.description}
                onChange={(event) =>
                  onChange({ ...editor, description: event.target.value })
                }
                maxLength={2000}
                rows={3}
              />
            </Field>
            <Field label="Tags" htmlFor="prompt-tags">
              <Input
                id="prompt-tags"
                value={editor.tags}
                onChange={(event) =>
                  onChange({ ...editor, tags: event.target.value })
                }
                placeholder="army, lab, naics"
              />
            </Field>
            <div className="flex gap-2">
              <Button type="submit" disabled={busy}>
                {busy ? "Saving..." : "Save"}
              </Button>
              <Button type="button" variant="outline" onClick={onClose}>
                Cancel
              </Button>
            </div>
          </form>
        )}
      </SheetContent>
    </Sheet>
  );
}

function Field({
  label,
  htmlFor,
  children,
}: {
  label: string;
  htmlFor: string;
  children: React.ReactNode;
}) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={htmlFor}>{label}</Label>
      {children}
    </div>
  );
}

function parseTags(raw: string): string[] {
  return raw
    .split(",")
    .map((tag) => tag.trim().toLowerCase())
    .filter((tag, index, all) => tag.length > 0 && all.indexOf(tag) === index);
}

function uniqueTags(items: PromptLibraryItem[]): string[] {
  return [
    ...new Set(items.flatMap((item) => item.meta.tags ?? []).filter(Boolean)),
  ].sort((a, b) => a.localeCompare(b));
}
