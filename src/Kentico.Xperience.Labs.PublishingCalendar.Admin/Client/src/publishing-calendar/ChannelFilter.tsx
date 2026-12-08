import {
  type CalendarFilters,
  contentHubChannelId,
  toggleContentHub,
  toggleWorkspace,
} from "./calendarModel";
import {
  FilterSection,
  type FilterOption,
  type FilterSectionToggleProps,
  OptionItem,
} from "./MultiSelectFilter";

interface ChannelFilterProps extends FilterSectionToggleProps {
  channelOptions: FilterOption[];
  /** Workspaces listed under the content hub option; omit (empty) to list none */
  workspaceOptions: FilterOption[];
  filters: CalendarFilters;
  OnChangeFilters: (filters: CalendarFilters) => void;
  testId: string;
}

/**
 * Channel checkbox list. The content hub option (reusable items) lists the user's workspaces under it:
 * (selected channels) OR (content hub items in the selected workspaces). Checking "Content hub" selects all
 * of its workspaces; checking some workspaces makes it indeterminate. Empty selection = no filtering.
 */
export const ChannelFilter = ({
  section,
  expanded,
  OnToggleExpanded: onToggleExpanded,
  channelOptions,
  workspaceOptions,
  filters,
  OnChangeFilters: onChangeFilters,
  testId,
}: ChannelFilterProps) => {
  const selected = new Set(filters.channelIds);
  const hubSelected = selected.has(contentHubChannelId);
  const selectedWorkspaces = new Set(filters.workspaceIds);
  const allWorkspaceIds = workspaceOptions.map((w) => w.id);
  const orderedChannelIds = channelOptions.map((o) => o.id);

  const toggleChannel = (id: number, checked: boolean) => {
    if (id === contentHubChannelId) {
      onChangeFilters(toggleContentHub(filters, checked));
      return;
    }
    const next = new Set(selected);
    if (checked) {
      next.add(id);
    } else {
      next.delete(id);
    }
    onChangeFilters({
      ...filters,
      channelIds: orderedChannelIds.filter((o) => next.has(o)),
    });
  };

  return (
    <FilterSection
      section={section}
      expanded={expanded}
      OnToggleExpanded={onToggleExpanded}
      label="Channel"
      appliedCount={filters.channelIds.length + filters.workspaceIds.length}
      OnClear={() => {
        onChangeFilters({ ...filters, channelIds: [], workspaceIds: [] });
      }}
      bodyTestId={testId}
    >
      <ul className="publishing-calendar__option-list">
        {channelOptions.map((o) => {
          const hasWorkspaces =
            o.id === contentHubChannelId && workspaceOptions.length > 0;
          return [
            <OptionItem
              key={o.id}
              option={o}
              checked={selected.has(o.id)}
              indeterminate={
                o.id === contentHubChannelId &&
                !hubSelected &&
                selectedWorkspaces.size > 0
              }
              OnToggle={toggleChannel}
              testId={testId}
            />,
            hasWorkspaces && (
              <li key={`${o.id}-workspaces`}>
                <ul
                  className="publishing-calendar__option-sublist"
                  aria-label={`${o.name}: workspaces`}
                  data-testid={`${testId}-workspaces`}
                >
                  {workspaceOptions.map((w) => (
                    <OptionItem
                      key={w.id}
                      option={w}
                      checked={hubSelected || selectedWorkspaces.has(w.id)}
                      OnToggle={(id, checked) => {
                        onChangeFilters(
                          toggleWorkspace(
                            filters,
                            id,
                            checked,
                            allWorkspaceIds,
                          ),
                        );
                      }}
                      testId={`${testId}-workspace`}
                    />
                  ))}
                </ul>
              </li>
            ),
          ];
        })}
      </ul>
    </FilterSection>
  );
};
