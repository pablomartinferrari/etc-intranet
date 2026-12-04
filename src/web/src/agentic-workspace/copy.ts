export const GENERAL_PROJECT_NAME = "General";
export const NEW_TOPIC_TITLE = "New topic";
export const TOPIC_HINT =
  "Start a new topic for each subject or task (e.g. 'Lab results review', 'Owner kickoff') so conversations stay focused.";

export function generalProjectId(projects: { id: string; name: string }[]): string | undefined {
  return projects.find((p) => p.name === GENERAL_PROJECT_NAME)?.id ?? projects[0]?.id;
}

export function displayFolderName(name: string, parentId?: string | null) {
  if (!parentId) return "Public";
  return name;
}

export function displayRepoPath(path?: string | null) {
  if (!path) return "";
  return path.replace(/^Root(?=\s*\/|$)/, "Public");
}
