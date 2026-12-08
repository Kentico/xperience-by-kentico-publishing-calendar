import fs from "node:fs";
import { restrictedFixturePath } from "../shared/config";

/** What DancingGoat's restricted e2e user can and cannot see (DemoDataRestrictedUserSummary). */
export interface RestrictedFixture {
  userName: string;
  userId: number;
  roleName: string;
  /** The only channel the user can view (website, View only: pages need page permissions) */
  websiteChannelId: number;
  /** Channels the user cannot view (the email channel) */
  hiddenChannelIds: number[];
  /** IDs of the workspaces with Content hub View (two of DancingGoat's four), by display name */
  visibleWorkspaceIds: number[];
  /** Display names of the workspaces with Content hub View, sorted */
  visibleWorkspaceNames: string[];
  /** A not-published page around today whose page permissions deny the user's role */
  deniedPageTitle: string;
  /** The workflow step the role works in ("Ready for review" of Article review); page Update is off until enabled */
  reviewStepId: number;
  reviewStepName: string;
}

export function readRestrictedFixture(): RestrictedFixture {
  return JSON.parse(
    fs.readFileSync(restrictedFixturePath, "utf8"),
  ) as RestrictedFixture;
}
