import classNames from 'classnames';
import React, { useCallback, useRef } from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { getGroupLabel, getRangeLabel, getValueLabel } from './filterLabels';
import {
  countActive,
  EMPTY_FILTER,
  FILTER_GROUPS,
  isRangeActive,
  MovieFilter,
  RANGE_GROUPS,
  setMode,
  setRange,
} from './movieFilter';
import styles from './MovieFilterChips.css';

interface MovieFilterChipsProps {
  filter: MovieFilter;
  // Gets the focus when the last chip is gone
  onEmpty: () => void;
  onChange: (filter: MovieFilter) => void;
}

interface Chip {
  id: string;
  label: string;
  title: string;
  isExcluded: boolean;
  next: MovieFilter;
}

function getChips(filter: MovieFilter): Chip[] {
  const values = FILTER_GROUPS.flatMap((group) =>
    filter.values[group].map((value) => {
      const label = getValueLabel(group, value);
      const isExcluded = value.mode === 'exclude';

      return {
        id: `${group}:${value.key}`,
        label,
        title: translate(
          isExcluded
            ? 'MovieFilterRemoveExcluded'
            : 'MovieFilterRemoveIncluded',
          { group: getGroupLabel(group), value: label }
        ),
        isExcluded,
        next: setMode(filter, group, value, null),
      };
    })
  );

  const ranges = RANGE_GROUPS.filter((group) =>
    isRangeActive(filter.ranges[group])
  ).map((group) => {
    const label = getRangeLabel(group, filter.ranges[group]);

    return {
      id: group,
      label,
      title: translate('MovieFilterRemoveIncluded', {
        group: getGroupLabel(group),
        value: label,
      }),
      isExcluded: false,
      next: setRange(filter, group, { from: null, to: null }),
    };
  });

  return [...values, ...ranges];
}

function MovieFilterChips({
  filter,
  onEmpty,
  onChange,
}: MovieFilterChipsProps) {
  const listRef = useRef<HTMLUListElement>(null);

  const handleRemove = useCallback(
    (next: MovieFilter, index: number) => {
      onChange(next);

      if (!countActive(next)) {
        onEmpty();
        return;
      }

      // The pressed chip disappears, stay near it with the keyboard
      window.setTimeout(() => {
        const chips =
          listRef.current?.querySelectorAll<HTMLElement>('[data-chip]');

        chips?.[Math.min(index, chips.length - 1)]?.focus();
      });
    },
    [onChange, onEmpty]
  );

  const handleClearPress = useCallback(() => {
    onChange(EMPTY_FILTER);
    onEmpty();
  }, [onChange, onEmpty]);

  const chips = getChips(filter);

  if (!chips.length) {
    return null;
  }

  return (
    <ul
      ref={listRef}
      className={styles.chips}
      aria-label={translate('MovieFilterActive')}
    >
      {chips.map(({ id, label, title, isExcluded, next }, index) => (
        <li key={id} className={styles.item}>
          <button
            type="button"
            data-chip={true}
            className={classNames(styles.chip, isExcluded && styles.excluded)}
            title={title}
            aria-label={title}
            onClick={() => handleRemove(next, index)}
          >
            <Icon
              className={styles.modeIcon}
              name={isExcluded ? icons.BLOCKLIST : icons.CHECK}
              size={12}
            />
            <span className={styles.label}>{label}</span>
            <Icon className={styles.removeIcon} name={icons.REMOVE} size={12} />
          </button>
        </li>
      ))}

      <li>
        <button
          type="button"
          className={styles.clear}
          onClick={handleClearPress}
        >
          {translate('MovieFilterClearAll')}
        </button>
      </li>
    </ul>
  );
}

export default MovieFilterChips;
