import {
  Button,
  ButtonColor,
  ButtonSize,
  Checkbox,
  Icon,
  Paper,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import {
  type CalendarFilters,
  type PublishingStatus,
  statusDefinitions,
} from "./calendarModel";
import { ChannelFilter } from "./ChannelFilter";
import {
  type FilterOption,
  type FilterOptionGroup,
  FilterSection,
  type FilterSectionKey,
  GroupedMultiSelectFilter,
  MultiSelectFilter,
} from "./MultiSelectFilter";

const panelId = "publishing-calendar-filters-content";

/** Status and the one-checkbox sections (locked, my review) start expanded; the longer option lists start collapsed */
const defaultExpandedSections: ReadonlySet<FilterSectionKey> = new Set([
  "status",
  "locked",
  "my-review",
]);

interface FilterPanelProps {
  collapsed: boolean;
  activeCount: number;
  hiddenStatuses: Set<PublishingStatus>;
  statusTotals: Map<PublishingStatus, number>;
  filters: CalendarFilters;
  contentTypeOptions: FilterOption[];
  languageOptions: FilterOption[];
  channelOptions: FilterOption[];
  /** Listed under the content hub channel option; empty when there is at most one */
  workspaceOptions: FilterOption[];
  workflowStepGroups: FilterOptionGroup[];
  /** Content locking setting: the locked section shows only when on */
  contentLockingEnabled: boolean;
  OnToggleCollapsed: () => void;
  OnToggleStatus: (status: PublishingStatus) => void;
  OnChangeFilters: (filters: CalendarFilters) => void;
  OnClear: () => void;
}

/**
 * Collapsible left panel of collapsible sections: status, locked (when content locking is on), my review and workflow step
 * (when there are workflows),
 * content type, language, channel (with workspaces under the content hub)
 */
export const FilterPanel = ({
  collapsed,
  activeCount,
  hiddenStatuses,
  statusTotals,
  filters,
  contentTypeOptions,
  languageOptions,
  channelOptions,
  workspaceOptions,
  workflowStepGroups,
  contentLockingEnabled,
  OnToggleCollapsed: onToggleCollapsed,
  OnToggleStatus: onToggleStatus,
  OnChangeFilters: onChangeFilters,
  OnClear: onClear,
}: FilterPanelProps) => {
  const toggleLabel = collapsed ? "Show filters" : "Hide filters";
  const [expandedSections, setExpandedSections] = useState<
    ReadonlySet<FilterSectionKey>
  >(defaultExpandedSections);
  const toggleSection = (section: FilterSectionKey) => {
    setExpandedSections((prev) => {
      const next = new Set(prev);
      if (!next.delete(section)) {
        next.add(section);
      }
      return next;
    });
  };
  const sectionToggle = (section: FilterSectionKey) => ({
    section,
    expanded: expandedSections.has(section),
    OnToggleExpanded: toggleSection,
  });

  return (
    <aside
      className={`publishing-calendar__filters${collapsed ? " publishing-calendar__filters--collapsed" : ""}`}
      aria-label="Filters"
      data-testid="publishing-calendar-filters"
      data-collapsed={collapsed}
      data-active-count={activeCount}
    >
      <Paper fullHeight className="publishing-calendar__surface">
        <div className="publishing-calendar__filters-header">
          <button
            type="button"
            className="publishing-calendar__filters-toggle"
            aria-expanded={!collapsed}
            aria-controls={panelId}
            aria-label={toggleLabel}
            title={toggleLabel}
            onClick={onToggleCollapsed}
            data-testid="publishing-calendar-filters-toggle"
          >
            <Icon name="xp-funnel" />
            {!collapsed && (
              <span className="publishing-calendar__filters-title">
                Filters
              </span>
            )}
            {activeCount > 0 && (
              <span
                className="publishing-calendar__filters-active-count"
                aria-label={`${activeCount} active`}
                data-testid="publishing-calendar-filters-active-count"
              >
                {activeCount}
              </span>
            )}
            <span className="publishing-calendar__filters-toggle-chevron">
              <Icon
                name={
                  collapsed
                    ? "xp-chevron-double-right"
                    : "xp-chevron-double-left"
                }
              />
            </span>
          </button>
        </div>

        <div
          id={panelId}
          className="publishing-calendar__filters-content"
          hidden={collapsed}
        >
          <FilterSection
            {...sectionToggle("status")}
            label="Status"
            appliedCount={hiddenStatuses.size}
          >
            <div
              className="publishing-calendar__legend"
              role="group"
              aria-label="Filter by status"
              data-testid="publishing-calendar-legend"
            >
              {statusDefinitions.map((s) => {
                const isVisible = !hiddenStatuses.has(s.status);
                return (
                  <button
                    key={s.status}
                    type="button"
                    className={`publishing-calendar__filter publishing-calendar__status--${s.status}`}
                    aria-pressed={isVisible}
                    title={`${s.description}. Click to ${isVisible ? "hide" : "show"}.`}
                    onClick={() => {
                      onToggleStatus(s.status);
                    }}
                    data-testid="publishing-calendar-status-filter"
                    data-status={s.status}
                  >
                    <Icon name={s.icon} />
                    <span className="publishing-calendar__filter-label">
                      {s.label}
                    </span>
                    <span
                      className="publishing-calendar__filter-count"
                      data-testid="publishing-calendar-status-filter-count"
                    >
                      {statusTotals.get(s.status) ?? 0}
                    </span>
                  </button>
                );
              })}
            </div>
          </FilterSection>

          {contentLockingEnabled && (
            <FilterSection
              {...sectionToggle("locked")}
              label="Locking"
              appliedCount={filters.lockedOnly ? 1 : 0}
              OnClear={() => {
                onChangeFilters({ ...filters, lockedOnly: false });
              }}
              bodyTestId="publishing-calendar-locked-filter"
            >
              <div className="publishing-calendar__select-option">
                <Checkbox
                  label="Only locked items"
                  checked={filters.lockedOnly}
                  onChange={(_, value) => {
                    onChangeFilters({ ...filters, lockedOnly: value });
                  }}
                />
                <span className="publishing-calendar__select-option-meta">
                  <Icon name="xp-lock" />
                </span>
              </div>
            </FilterSection>
          )}

          {workflowStepGroups.length > 0 && (
            <FilterSection
              {...sectionToggle("my-review")}
              label="Review"
              appliedCount={filters.onlyAwaitingMyReview ? 1 : 0}
              OnClear={() => {
                onChangeFilters({ ...filters, onlyAwaitingMyReview: false });
              }}
              bodyTestId="publishing-calendar-my-review-filter"
            >
              <p className="publishing-calendar__filter-hint">
                Items in workflow steps your roles can work in, that you can
                edit. Drafts are left out.
              </p>
              <div className="publishing-calendar__select-option">
                <Checkbox
                  label="Waiting on my review"
                  checked={filters.onlyAwaitingMyReview}
                  onChange={(_, value) => {
                    onChangeFilters({
                      ...filters,
                      onlyAwaitingMyReview: value,
                    });
                  }}
                />
                <span className="publishing-calendar__select-option-meta">
                  <Icon name="xp-user" />
                </span>
              </div>
            </FilterSection>
          )}

          {workflowStepGroups.length > 0 && (
            <GroupedMultiSelectFilter
              {...sectionToggle("workflow-step")}
              label="Workflow step"
              hint="Shows only items currently in the selected steps."
              groups={workflowStepGroups}
              selectedIds={filters.workflowStepIds}
              OnChange={(ids) => {
                onChangeFilters({ ...filters, workflowStepIds: ids });
              }}
              testId="publishing-calendar-workflow-step-filter"
              groupTestId="publishing-calendar-workflow-group"
              groupIdAttribute="workflow-id"
            />
          )}
          <MultiSelectFilter
            {...sectionToggle("content-type")}
            label="Content type"
            options={contentTypeOptions}
            selectedIds={filters.contentTypeIds}
            OnChange={(ids) => {
              onChangeFilters({ ...filters, contentTypeIds: ids });
            }}
            testId="publishing-calendar-content-type-filter"
          />
          <MultiSelectFilter
            {...sectionToggle("language")}
            label="Language"
            options={languageOptions}
            selectedIds={filters.languageIds}
            OnChange={(ids) => {
              onChangeFilters({ ...filters, languageIds: ids });
            }}
            testId="publishing-calendar-language-filter"
          />
          <ChannelFilter
            {...sectionToggle("channel")}
            channelOptions={channelOptions}
            workspaceOptions={workspaceOptions}
            filters={filters}
            OnChangeFilters={onChangeFilters}
            testId="publishing-calendar-channel-filter"
          />
        </div>

        {!collapsed && (
          <div className="publishing-calendar__filters-footer">
            <Button
              label="Clear filters"
              icon="xp-times"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              disabled={activeCount === 0}
              onClick={onClear}
              dataTestId={"publishing-calendar-filters-clear" as TestId}
            />
          </div>
        )}
      </Paper>
    </aside>
  );
};
