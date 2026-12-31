import { useQueryClient } from '@tanstack/react-query';
import classNames from 'classnames';
import React, {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
} from 'react';
import { useDispatch, useSelector } from 'react-redux';
import { useHistory, useLocation } from 'react-router';
import * as commandNames from 'Commands/commandNames';
import Alert from 'Components/Alert';
import SelectInput, { SelectInputOption } from 'Components/Form/SelectInput';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { icons, kinds } from 'Helpers/Props';
import { executeCommand } from 'Store/Actions/commandActions';
import createCommandExecutingSelector from 'Store/Selectors/createCommandExecutingSelector';
import createDimensionsSelector from 'Store/Selectors/createDimensionsSelector';
import { InputChanged } from 'typings/inputs';
import getPathWithUrlBase from 'Utilities/getPathWithUrlBase';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import MovieDetailsModal from './Details/MovieDetailsModal';
import {
  applyFilter,
  buildIndex,
  countActive,
  EMPTY_FILTER,
  getValueKey,
  MovieFilter,
  normalizeText,
  parseFilter,
  setMode,
} from './Filter/movieFilter';
import MovieFilterButton from './Filter/MovieFilterButton';
import MovieFilterChips from './Filter/MovieFilterChips';
import MovieFilterPanel from './Filter/MovieFilterPanel';
import Movie from './Movie';
import { describeApiError } from './movieErrors';
import MovieGrid from './MovieGrid';
import MovieSearchField from './MovieSearchField';
import useMovies, { MOVIES_PATH, useToggleMovieMonitored } from './useMovies';
import styles from './MovieIndex.css';

const VIEW_STORAGE_KEY = 'whisparr.movies.view';
const FILTER_STORAGE_KEY = 'whisparr.movies.filter';

type MovieStatus = 'all' | 'onDisk' | 'missing' | 'monitored';
type MovieSort = 'title' | 'year' | 'added' | 'studio';

interface View {
  filter: MovieStatus;
  sort: MovieSort;
  descending: boolean;
}

const DEFAULT_VIEW: View = {
  filter: 'all',
  sort: 'title',
  descending: false,
};

const FILTERS: { key: MovieStatus; label: string }[] = [
  { key: 'all', label: 'All' },
  { key: 'onDisk', label: 'MovieOnDisk' },
  { key: 'missing', label: 'Missing' },
  { key: 'monitored', label: 'Monitored' },
];

const PREDICATES: Record<MovieStatus, (movie: Movie) => boolean> = {
  all: () => true,
  onDisk: (movie) => movie.hasFile,
  missing: (movie) => !movie.hasFile,
  monitored: (movie) => movie.monitored,
};

const SORTS: MovieSort[] = ['title', 'year', 'added', 'studio'];

const collator = new Intl.Collator('en', {
  numeric: true,
  sensitivity: 'base',
});

function sortTitle(title = '') {
  return title.replace(/^(the|a|an)\s+/i, '');
}

function loadView(): View {
  try {
    const stored = window.localStorage.getItem(VIEW_STORAGE_KEY);
    const view = stored
      ? { ...DEFAULT_VIEW, ...(JSON.parse(stored) as Partial<View>) }
      : DEFAULT_VIEW;

    return FILTERS.some(({ key }) => key === view.filter) &&
      SORTS.includes(view.sort)
      ? view
      : DEFAULT_VIEW;
  } catch {
    return DEFAULT_VIEW;
  }
}

function loadFilter(): MovieFilter {
  try {
    return parseFilter(window.localStorage.getItem(FILTER_STORAGE_KEY));
  } catch {
    return EMPTY_FILTER;
  }
}

function remember(key: string, value: unknown) {
  try {
    window.localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Private mode or storage full, it just won't be remembered
  }
}

function compare(a: Movie, b: Movie, sort: MovieSort) {
  switch (sort) {
    case 'year':
      return (a.year ?? 0) - (b.year ?? 0);
    case 'added':
      // Ids are handed out in the order movies are added
      return a.id - b.id;
    case 'studio':
      return collator.compare(a.studioTitle ?? '', b.studioTitle ?? '');
    default:
      return 0;
  }
}

function MovieIndex() {
  const dispatch = useDispatch();
  const queryClient = useQueryClient();
  const history = useHistory();
  const location = useLocation();
  const scrollerRef = useRef<HTMLDivElement>(null);

  const { isSmallScreen } = useSelector(createDimensionsSelector());
  const { movies, isLoaded, isFetching, error, refetch } = useMovies();
  const {
    savingId,
    error: monitorError,
    toggleMonitored,
  } = useToggleMovieMonitored();

  const isRefreshing = useSelector(
    createCommandExecutingSelector(commandNames.REFRESH_MOVIES)
  );
  const wasRefreshing = usePrevious(isRefreshing);

  const [view, setView] = useState<View>(loadView);
  const [filter, setFilter] = useState<MovieFilter>(loadFilter);
  const [isFilterOpen, setIsFilterOpen] = useState(false);
  const filterButtonRef = useRef<HTMLButtonElement>(null);
  const [term, setTerm] = useState('');

  // /movies?movie=12 opens the details of that movie
  const [openId, setOpenId] = useState<number | null>(
    () => Number(new URLSearchParams(location.search).get('movie')) || null
  );

  useEffect(() => {
    remember(VIEW_STORAGE_KEY, view);
  }, [view]);

  useEffect(() => {
    remember(FILTER_STORAGE_KEY, filter);
  }, [filter]);

  useEffect(() => {
    if (wasRefreshing && !isRefreshing) {
      queryClient.invalidateQueries({ queryKey: [MOVIES_PATH] });
    }
  }, [wasRefreshing, isRefreshing, queryClient]);

  // Everything that only depends on the library, so typing stays fast
  const filterIndex = useMemo(() => buildIndex(movies), [movies]);

  const indexed = useMemo(
    () =>
      filterIndex.items.map(({ movie, keys }) => ({
        movie,
        keys,
        title: sortTitle(movie.title),
        text: normalizeText(
          [
            movie.title,
            movie.studioTitle,
            movie.year,
            ...(movie.performers ?? []).map((p) => p.name),
          ].join(' ')
        ),
      })),
    [filterIndex]
  );

  const sorted = useMemo(() => {
    const direction = view.descending ? -1 : 1;

    return [...indexed].sort((a, b) => {
      const result = compare(a.movie, b.movie, view.sort) * direction;

      if (result) {
        return result;
      }

      return (
        collator.compare(a.title, b.title) *
        (view.sort === 'title' ? direction : 1)
      );
    });
  }, [indexed, view.sort, view.descending]);

  const searched = useMemo(() => {
    const words = normalizeText(term).split(/\s+/).filter(Boolean);

    return sorted.filter(({ text }) =>
      words.every((word) => text.includes(word))
    );
  }, [sorted, term]);

  const { matches: found, counts: facetCounts } = useMemo(
    () => applyFilter(searched, filter, PREDICATES[view.filter]),
    [searched, filter, view.filter]
  );

  const counts = useMemo(
    () =>
      FILTERS.reduce(
        (acc, { key }) => ({
          ...acc,
          [key]: found.filter(PREDICATES[key]).length,
        }),
        {} as Record<MovieStatus, number>
      ),
    [found]
  );

  const visible = useMemo(
    () => found.filter(PREDICATES[view.filter]),
    [found, view.filter]
  );

  const sizeOnDisk = useMemo(
    () => visible.reduce((acc, movie) => acc + (movie.sizeOnDisk ?? 0), 0),
    [visible]
  );

  const sortOptions: SelectInputOption[] = useMemo(
    () => [
      { key: 'title', value: translate('Title') },
      { key: 'year', value: translate('Year') },
      { key: 'added', value: translate('Added') },
      { key: 'studio', value: translate('Studio') },
    ],
    []
  );

  const handleSortChange = useCallback(({ value }: InputChanged<string>) => {
    const sort = value as MovieSort;

    // Newest first is what people look for with a date
    setView((v) => ({
      ...v,
      sort,
      descending: sort === 'year' || sort === 'added',
    }));
  }, []);

  const handleDirectionPress = useCallback(() => {
    setView((v) => ({ ...v, descending: !v.descending }));
  }, []);

  const handleStatusPress = useCallback((status: MovieStatus) => {
    setView((v) => ({ ...v, filter: status }));
  }, []);

  const handleFilterOpen = useCallback(() => {
    setIsFilterOpen(true);
  }, []);

  const focusFilterButton = useCallback(() => {
    window.setTimeout(() => filterButtonRef.current?.focus());
  }, []);

  const handleFilterClose = useCallback(() => {
    setIsFilterOpen(false);
    focusFilterButton();
  }, [focusFilterButton]);

  // From the details of a movie: a fresh start, so all movies of it are there
  const handleGenrePress = useCallback(
    (genre: string) => {
      setOpenId(null);

      if (location.search) {
        history.replace(location.pathname);
      }

      setTerm('');
      setView((v) => ({ ...v, filter: 'all' }));
      setFilter(
        setMode(
          EMPTY_FILTER,
          'genre',
          { key: getValueKey('genre', genre), label: genre },
          'include'
        )
      );
    },
    [history, location]
  );

  const handleResetPress = useCallback(() => {
    setTerm('');
    setView((v) => ({ ...v, filter: 'all' }));
    setFilter(EMPTY_FILTER);
  }, []);

  const handleAddPress = useCallback(() => {
    history.push(getPathWithUrlBase('/movies/add'));
  }, [history]);

  const handleRefreshPress = useCallback(() => {
    dispatch(executeCommand({ name: commandNames.REFRESH_MOVIES }));
  }, [dispatch]);

  const handleRetryPress = useCallback(() => {
    refetch();
  }, [refetch]);

  const handleModalClose = useCallback(() => {
    const closedId = openId;

    setOpenId(null);

    if (location.search) {
      history.replace(location.pathname);
    }

    // Give keyboard users back their place in the grid
    window.setTimeout(() => {
      document
        .querySelector<HTMLElement>(`[data-movie-id="${closedId}"]`)
        ?.focus({ preventScroll: true });
    });
  }, [openId, history, location]);

  const openMovie = useMemo(
    () => movies.find((movie) => movie.id === openId),
    [movies, openId]
  );

  const directionLabel = translate(
    view.descending ? 'MovieSortedDescending' : 'MovieSortedAscending'
  );

  return (
    <PageContent title={translate('Movies')}>
      <PageToolbar>
        <PageToolbarSection>
          <PageToolbarButton
            label={translate('AddMovie')}
            iconName={icons.ADD}
            onPress={handleAddPress}
          />
          <PageToolbarButton
            label={translate('RefreshMovies')}
            iconName={icons.REFRESH}
            isSpinning={isRefreshing}
            isDisabled={!movies.length}
            onPress={handleRefreshPress}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody ref={scrollerRef} scrollPositionKey="movies">
        {movies.length ? (
          <>
            <div className={styles.controls}>
              <div className={styles.searchRow}>
                <MovieSearchField
                  value={term}
                  label={translate('MovieFilterPlaceholder')}
                  onChange={setTerm}
                />

                <MovieFilterButton
                  ref={filterButtonRef}
                  activeCount={countActive(filter)}
                  isOpen={isFilterOpen}
                  onPress={handleFilterOpen}
                />
              </div>

              <div
                className={styles.filters}
                role="group"
                aria-label={translate('Filter')}
              >
                {FILTERS.map(({ key, label }) => (
                  <button
                    key={key}
                    type="button"
                    aria-pressed={view.filter === key}
                    className={classNames(
                      styles.filter,
                      view.filter === key && styles.filterSelected
                    )}
                    onClick={() => handleStatusPress(key)}
                  >
                    {translate(label)}
                    <span className={styles.count}>
                      {counts[key].toLocaleString()}
                    </span>
                  </button>
                ))}
              </div>

              <div className={styles.sort}>
                <label className={styles.sortField}>
                  <span className={styles.sortLabel}>
                    {translate('SortBy')}
                  </span>
                  <SelectInput
                    className={styles.sortSelect}
                    name="sort"
                    value={view.sort}
                    values={sortOptions}
                    onChange={handleSortChange}
                  />
                </label>

                <Link
                  className={styles.direction}
                  title={directionLabel}
                  aria-label={directionLabel}
                  onPress={handleDirectionPress}
                >
                  <Icon
                    name={
                      view.descending
                        ? icons.SORT_ORDER_DESCENDING
                        : icons.SORT_ORDER_ASCENDING
                    }
                    size={16}
                  />
                </Link>
              </div>
            </div>

            <MovieFilterChips
              filter={filter}
              onEmpty={focusFilterButton}
              onChange={setFilter}
            />

            <div className={styles.summary} role="status">
              {translate(
                visible.length === 1 ? 'MovieSummaryOne' : 'MovieSummary',
                {
                  count: visible.length.toLocaleString(),
                  size: formatBytes(sizeOnDisk) || '0 B',
                }
              )}
            </div>
          </>
        ) : null}

        {monitorError ? (
          <Alert kind={kinds.DANGER}>{monitorError}</Alert>
        ) : null}

        {isFetching && !isLoaded ? <LoadingIndicator /> : null}

        {error && !isLoaded && !isFetching ? (
          <div className={styles.message}>
            <h2 className={styles.messageTitle}>
              {translate('MoviesLoadError')}
            </h2>
            <p>{describeApiError(error) || translate('MoviesLoadErrorHelp')}</p>
            <Button kind={kinds.PRIMARY} onPress={handleRetryPress}>
              {translate('TryAgain')}
            </Button>
          </div>
        ) : null}

        {isLoaded && !movies.length ? (
          <div className={styles.message}>
            <Icon
              className={styles.messageIcon}
              name={icons.MOVIES}
              size={40}
            />
            <h2 className={styles.messageTitle}>{translate('NoMovies')}</h2>
            <p>{translate('NoMoviesHelp')}</p>
            <Button kind={kinds.PRIMARY} to="/movies/add">
              <Icon name={icons.ADD} /> {translate('AddMovie')}
            </Button>
          </div>
        ) : null}

        {movies.length && !visible.length ? (
          <div className={styles.message}>
            <h2 className={styles.messageTitle}>
              {translate('NoMoviesMatch')}
            </h2>
            <Button onPress={handleResetPress}>
              {translate('MovieShowAll')}
            </Button>
          </div>
        ) : null}

        {visible.length ? (
          <MovieGrid
            movies={visible}
            savingId={savingId}
            scrollerRef={scrollerRef}
            isSmallScreen={isSmallScreen}
            onOpen={setOpenId}
            onToggleMonitored={toggleMonitored}
          />
        ) : null}
      </PageContentBody>

      <MovieFilterPanel
        isOpen={isFilterOpen}
        filter={filter}
        index={filterIndex}
        counts={facetCounts}
        resultCount={visible.length}
        noGenresMessage={
          <>
            <span>{translate('MovieFilterNoGenres')}</span>
            <SpinnerButton
              isSpinning={isRefreshing}
              onPress={handleRefreshPress}
            >
              <Icon name={icons.REFRESH} /> {translate('RefreshMovies')}
            </SpinnerButton>
          </>
        }
        onChange={setFilter}
        onClose={handleFilterClose}
      />

      <MovieDetailsModal
        movie={openMovie}
        isSavingMonitored={savingId === openId}
        monitorError={monitorError}
        onToggleMonitored={toggleMonitored}
        onGenrePress={handleGenrePress}
        onModalClose={handleModalClose}
      />
    </PageContent>
  );
}

export default MovieIndex;
