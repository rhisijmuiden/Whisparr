import classNames from 'classnames';
import React, {
  ChangeEvent,
  ReactNode,
  useCallback,
  useId,
  useMemo,
  useState,
} from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { getGroupLabel, getValueLabel } from './filterLabels';
import {
  FilterGroup,
  FilterMode,
  FilterOption,
  FilterValue,
  hasMatchAll,
  normalizeText,
  UNKNOWN,
} from './movieFilter';
import MovieFilterValue from './MovieFilterValue';
import styles from './MovieFilterGroup.css';

const FIRST_VALUES = 8;
const MORE_VALUES = 40;

interface MovieFilterGroupProps {
  group: FilterGroup;
  options: FilterOption[];
  counts: Map<string, number>;
  selected: FilterValue[];
  isMatchAll: boolean;
  isInitiallyOpen: boolean;
  // Shown instead of the values
  emptyMessage?: ReactNode;
  note?: string;
  onModeChange: (
    group: FilterGroup,
    value: Pick<FilterValue, 'key' | 'label'>,
    mode: FilterMode | null
  ) => void;
  onMatchAllChange: (group: FilterGroup, isAll: boolean) => void;
}

function MovieFilterGroup({
  group,
  options,
  counts,
  selected,
  isMatchAll,
  isInitiallyOpen,
  emptyMessage,
  note,
  onModeChange,
  onMatchAllChange,
}: MovieFilterGroupProps) {
  const id = useId();
  const [isOpen, setIsOpen] = useState(isInitiallyOpen);
  const [term, setTerm] = useState('');
  const [limit, setLimit] = useState(FIRST_VALUES);

  const label = getGroupLabel(group);

  // Chosen values can be gone from the library, they can still be switched off
  const all = useMemo(() => {
    const known = new Set(options.map((o) => o.key));
    const gone = selected.filter((v) => !known.has(v.key));

    return [...gone.map(({ key, label }) => ({ key, label })), ...options].map(
      (option) => ({
        option,
        text: normalizeText(getValueLabel(group, option)),
      })
    );
  }, [group, options, selected]);

  const { shown, hiddenCount } = useMemo(() => {
    const words = normalizeText(term).split(/\s+/).filter(Boolean);
    const found = all
      .filter(({ text }) => words.every((word) => text.includes(word)))
      .map(({ option }) => option);
    const known = found.filter((o) => o.key !== UNKNOWN);
    const unknown = found.filter((o) => o.key === UNKNOWN);
    const first = known.slice(0, limit);
    const rest = known.slice(limit);

    // A chosen value is never hidden behind "Show more"
    const chosen = new Set(selected.map((v) => v.key));
    const chosenRest = rest.filter((o) => chosen.has(o.key));

    return {
      shown: [...first, ...chosenRest, ...unknown],
      hiddenCount: rest.length - chosenRest.length,
    };
  }, [all, term, limit, selected]);

  const modes = useMemo(
    () => new Map(selected.map((v) => [v.key, v.mode])),
    [selected]
  );

  const handleTogglePress = useCallback(() => {
    setIsOpen((v) => !v);
  }, []);

  const handleTermChange = useCallback(
    (event: ChangeEvent<HTMLInputElement>) => {
      setTerm(event.target.value);
      setLimit(event.target.value ? MORE_VALUES : FIRST_VALUES);
    },
    []
  );

  const handleMorePress = useCallback(() => {
    setLimit((v) => v + MORE_VALUES);
  }, []);

  const handleModeChange = useCallback(
    (value: Pick<FilterValue, 'key' | 'label'>, mode: FilterMode | null) => {
      onModeChange(group, value, mode);
    },
    [group, onModeChange]
  );

  const searchLabel = translate('MovieFilterSearchGroup', {
    group: label.toLowerCase(),
  });

  return (
    <section className={styles.group}>
      <h3 className={styles.header}>
        <button
          type="button"
          className={styles.toggle}
          aria-expanded={isOpen}
          aria-controls={`${id}-body`}
          onClick={handleTogglePress}
        >
          {label}
          {selected.length ? (
            <span className={styles.selectedCount}>
              {translate('MovieFilterChosen', { count: selected.length })}
            </span>
          ) : null}
          <Icon
            className={classNames(styles.caret, isOpen && styles.caretOpen)}
            name={icons.CARET_DOWN}
            size={14}
          />
        </button>
      </h3>

      <div id={`${id}-body`} className={styles.body} hidden={!isOpen}>
        {isOpen && emptyMessage ? (
          <div className={styles.empty}>{emptyMessage}</div>
        ) : null}

        {isOpen && !emptyMessage ? (
          <>
            {options.length > FIRST_VALUES ? (
              <div className={styles.search}>
                <Icon
                  className={styles.searchIcon}
                  name={icons.SEARCH}
                  size={13}
                />
                <input
                  className={styles.searchInput}
                  type="text"
                  name={`movieFilter-${group}`}
                  value={term}
                  placeholder={searchLabel}
                  aria-label={searchLabel}
                  autoComplete="off"
                  spellCheck={false}
                  onChange={handleTermChange}
                />
              </div>
            ) : null}

            {hasMatchAll(group) ? (
              <div
                className={styles.match}
                role="radiogroup"
                aria-label={translate('MovieFilterMatchLabel', {
                  group: label,
                })}
              >
                {[false, true].map((isAll) => (
                  <label key={String(isAll)} className={styles.matchOption}>
                    <input
                      type="radio"
                      name={`${id}-match`}
                      checked={isMatchAll === isAll}
                      onChange={() => onMatchAllChange(group, isAll)}
                    />
                    <span>
                      {translate(
                        isAll ? 'MovieFilterMatchAll' : 'MovieFilterMatchAny',
                        { group: label.toLowerCase() }
                      )}
                    </span>
                  </label>
                ))}
              </div>
            ) : null}

            {shown.length ? (
              <>
                <div className={styles.columns} aria-hidden={true}>
                  <span>{translate('MovieFilterInclude')}</span>
                  <span>{translate('MovieFilterExclude')}</span>
                </div>

                <ul className={styles.values}>
                  {shown.map(({ key, label: value }) => (
                    <MovieFilterValue
                      key={key}
                      value={key}
                      storedLabel={value}
                      label={getValueLabel(group, { key, label: value })}
                      count={counts.get(key) ?? 0}
                      mode={modes.get(key) ?? null}
                      onModeChange={handleModeChange}
                    />
                  ))}
                </ul>
              </>
            ) : (
              <p className={styles.nothing} role="status">
                {term
                  ? translate('MovieFilterNothingFound', { term })
                  : translate('MovieFilterNoValues')}
              </p>
            )}

            {hiddenCount ? (
              <button
                type="button"
                className={styles.more}
                onClick={handleMorePress}
              >
                {translate('MovieFilterShowMore', {
                  count: hiddenCount.toLocaleString(),
                })}
              </button>
            ) : null}

            {note ? <p className={styles.note}>{note}</p> : null}
          </>
        ) : null}
      </div>
    </section>
  );
}

export default MovieFilterGroup;
