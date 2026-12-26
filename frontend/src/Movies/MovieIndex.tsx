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
import Movie from './Movie';
import { describeApiError } from './movieErrors';
import MovieGrid from './MovieGrid';
import MovieSearchField from './MovieSearchField';
import useMovies, { MOVIES_PATH, useToggleMovieMonitored } from './useMovies';
import styles from './MovieIndex.css';

const VIEW_STORAGE_KEY = 'whisparr.movies.view';

type MovieFilter = 'all' | 'onDisk' | 'missing' | 'monitored';
type MovieSort = 'title' | 'year' | 'added' | 'studio';

interface View {
  filter: MovieFilter;
  sort: MovieSort;
  descending: boolean;
}

const DEFAULT_VIEW: View = {
  filter: 'all',
  sort: 'title',
  descending: false,
};

const FILTERS: { key: MovieFilter; label: string }[] = [
  { key: 'all', label: 'All' },
  { key: 'onDisk', label: 'MovieOnDisk' },
  { key: 'missing', label: 'Missing' },
  { key: 'monitored', label: 'Monitored' },
];

const PREDICATES: Record<MovieFilter, (movie: Movie) => boolean> = {
  all: () => true,
  onDisk: (movie) => movie.hasFile,
  missing: (movie) => !movie.hasFile,
  monitored: (movie) => movie.monitored,
};

const collator = new Intl.Collator('en', {
  numeric: true,
  sensitivity: 'base',
});

function sortTitle(title = '') {
  return title.replace(/^(the|a|an)\s+/i, '');
}

function normalize(value = '') {
  return value
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
}

function loadView(): View {
  try {
    const stored = window.localStorage.getItem(VIEW_STORAGE_KEY);
    const view = stored
      ? { ...DEFAULT_VIEW, ...(JSON.parse(stored) as Partial<View>) }
      : DEFAULT_VIEW;

    return view.filter in PREDICATES ? view : DEFAULT_VIEW;
  } catch {
    return DEFAULT_VIEW;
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
  const [term, setTerm] = useState('');

  // /movies?movie=12 opens the details of that movie
  const [openId, setOpenId] = useState<number | null>(
    () => Number(new URLSearchParams(location.search).get('movie')) || null
  );

  useEffect(() => {
    try {
      window.localStorage.setItem(VIEW_STORAGE_KEY, JSON.stringify(view));
    } catch {
      // Private mode or storage full, the view just won't be remembered
    }
  }, [view]);

  useEffect(() => {
    if (wasRefreshing && !isRefreshing) {
      queryClient.invalidateQueries({ queryKey: [MOVIES_PATH] });
    }
  }, [wasRefreshing, isRefreshing, queryClient]);

  // Everything that only depends on the library, so typing stays fast
  const indexed = useMemo(
    () =>
      movies.map((movie) => ({
        movie,
        title: sortTitle(movie.title),
        text: normalize(
          [
            movie.title,
            movie.studioTitle,
            movie.year,
            ...(movie.performers ?? []).map((p) => p.name),
          ].join(' ')
        ),
      })),
    [movies]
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

  const found = useMemo(() => {
    const words = normalize(term).split(/\s+/).filter(Boolean);

    return sorted
      .filter(({ text }) => words.every((word) => text.includes(word)))
      .map(({ movie }) => movie);
  }, [sorted, term]);

  const counts = useMemo(
    () =>
      FILTERS.reduce(
        (acc, { key }) => ({
          ...acc,
          [key]: found.filter(PREDICATES[key]).length,
        }),
        {} as Record<MovieFilter, number>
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

  const handleFilterPress = useCallback((filter: MovieFilter) => {
    setView((v) => ({ ...v, filter }));
  }, []);

  const handleResetPress = useCallback(() => {
    setTerm('');
    setView((v) => ({ ...v, filter: 'all' }));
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
              <MovieSearchField
                value={term}
                label={translate('MovieFilterPlaceholder')}
                onChange={setTerm}
              />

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
                    onClick={() => handleFilterPress(key)}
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

      <MovieDetailsModal
        movie={openMovie}
        isSavingMonitored={savingId === openId}
        monitorError={monitorError}
        onToggleMonitored={toggleMonitored}
        onModalClose={handleModalClose}
      />
    </PageContent>
  );
}

export default MovieIndex;
