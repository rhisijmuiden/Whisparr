import React, { ReactNode, useCallback } from 'react';
import Button from 'Components/Link/Button';
import Modal from 'Components/Modal/Modal';
import ModalContent from 'Components/Modal/ModalContent';
import ModalHeader from 'Components/Modal/ModalHeader';
import Scroller from 'Components/Scroller/Scroller';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import {
  countActive,
  EMPTY_FILTER,
  FacetCounts,
  FILTER_GROUPS,
  FilterGroup,
  FilterMode,
  FilterRange,
  FilterValue,
  hasMatchAll,
  MovieFilter,
  MovieFilterIndex,
  RANGE_GROUPS,
  RangeGroup,
  setMatchAll,
  setMode,
  setRange,
} from './movieFilter';
import MovieFilterGroup from './MovieFilterGroup';
import MovieFilterRange from './MovieFilterRange';
import styles from './MovieFilterPanel.css';

const OPEN_GROUPS: FilterGroup[] = ['genre', 'language'];

type SetFilter = (update: (filter: MovieFilter) => MovieFilter) => void;

interface MovieFilterPanelProps {
  isOpen: boolean;
  filter: MovieFilter;
  index: MovieFilterIndex;
  counts: FacetCounts;
  resultCount: number;
  groups?: FilterGroup[];
  // Replaces the genres while no movie has one
  noGenresMessage?: ReactNode;
  onChange: SetFilter;
  onClose: () => void;
}

function MovieFilterPanelContent({
  filter,
  index,
  counts,
  resultCount,
  groups = FILTER_GROUPS,
  noGenresMessage,
  onChange,
  onClose,
}: Omit<MovieFilterPanelProps, 'isOpen'>) {
  const handleModeChange = useCallback(
    (
      group: FilterGroup,
      value: Pick<FilterValue, 'key' | 'label'>,
      mode: FilterMode | null
    ) => {
      onChange((current) => setMode(current, group, value, mode));
    },
    [onChange]
  );

  const handleMatchAllChange = useCallback(
    (group: FilterGroup, isAll: boolean) => {
      if (hasMatchAll(group)) {
        onChange((current) => setMatchAll(current, group, isAll));
      }
    },
    [onChange]
  );

  const handleRangeChange = useCallback(
    (group: RangeGroup, range: FilterRange) => {
      onChange((current) => setRange(current, group, range));
    },
    [onChange]
  );

  const handleClearPress = useCallback(() => {
    onChange(() => EMPTY_FILTER);
  }, [onChange]);

  const hasGenres = index.options.genre.some((option) => option.key);
  const isActive = !!countActive(filter);

  return (
    <ModalContent onModalClose={onClose}>
      <ModalHeader className={styles.header}>
        {translate('Filters')}
      </ModalHeader>

      <Scroller className={styles.scroller} scrollDirection="vertical">
        {groups.map((group) => (
          <MovieFilterGroup
            key={group}
            group={group}
            options={index.options[group]}
            counts={counts[group]}
            selected={filter.values[group]}
            isMatchAll={hasMatchAll(group) && filter.matchAll[group]}
            isInitiallyOpen={
              OPEN_GROUPS.includes(group) || !!filter.values[group].length
            }
            emptyMessage={
              group === 'genre' && !hasGenres && !filter.values.genre.length
                ? noGenresMessage
                : undefined
            }
            note={
              group === 'language' && index.hasStudioLanguages
                ? translate('MovieFilterLanguageNote')
                : undefined
            }
            onModeChange={handleModeChange}
            onMatchAllChange={handleMatchAllChange}
          />
        ))}

        {RANGE_GROUPS.map((group) => (
          <MovieFilterRange
            key={group}
            group={group}
            range={filter.ranges[group]}
            bounds={index.bounds[group]}
            onChange={handleRangeChange}
          />
        ))}
      </Scroller>

      <div className={styles.footer}>
        <Button
          className={styles.footerButton}
          isDisabled={!isActive}
          onPress={handleClearPress}
        >
          {translate('MovieFilterClearAll')}
        </Button>

        <Button
          className={styles.showButton}
          kind={kinds.PRIMARY}
          onPress={onClose}
        >
          <span role="status">
            {translate(
              resultCount === 1 ? 'MovieFilterShowOne' : 'MovieFilterShow',
              { count: resultCount.toLocaleString() }
            )}
          </span>
        </Button>
      </div>
    </ModalContent>
  );
}

/**
 * A drawer beside the movies, so the result of every choice is visible at once.
 * On a small screen it is a full page.
 */
function MovieFilterPanel({
  isOpen,
  onClose,
  ...otherProps
}: MovieFilterPanelProps) {
  return (
    <Modal
      className={styles.drawer}
      backdropClassName={styles.backdrop}
      size="small"
      isOpen={isOpen}
      onModalClose={onClose}
    >
      <MovieFilterPanelContent onClose={onClose} {...otherProps} />
    </Modal>
  );
}

export default MovieFilterPanel;
