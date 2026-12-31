import React, { useCallback, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import useDebounce from 'Helpers/Hooks/useDebounce';
import { icons, kinds } from 'Helpers/Props';
import {
  applyFilter,
  buildIndex,
  countActive,
  EMPTY_FILTER,
  FilterGroup,
  MovieFilter,
} from 'Movies/Filter/movieFilter';
import MovieFilterButton from 'Movies/Filter/MovieFilterButton';
import MovieFilterChips from 'Movies/Filter/MovieFilterChips';
import MovieFilterPanel from 'Movies/Filter/MovieFilterPanel';
import Movie from 'Movies/Movie';
import { describeApiError } from 'Movies/movieErrors';
import MovieSearchField from 'Movies/MovieSearchField';
import useMovies, { MOVIE_LOOKUP_PATH } from 'Movies/useMovies';
import translate from 'Utilities/String/translate';
import AddMovieModal from './AddMovieModal';
import AddMovieResult from './AddMovieResult';
import styles from './AddMovie.css';

const METADATA_SOURCE_PATH = '/settings/metadatasource';
const NO_RESULTS: readonly Movie[] = [];

// Movies that are not in the library have no quality
const GROUPS: FilterGroup[] = ['genre', 'language', 'studio', 'performer'];

function AddMovie() {
  const location = useLocation();
  const [term, setTerm] = useState(
    () => new URLSearchParams(location.search).get('term') ?? ''
  );
  const [selected, setSelected] = useState<Movie | null>(null);
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [filter, setFilter] = useState<MovieFilter>(EMPTY_FILTER);
  const [isFilterOpen, setIsFilterOpen] = useState(false);
  const filterButtonRef = useRef<HTMLButtonElement>(null);

  const trimmed = term.trim();
  const query = useDebounce(trimmed, 400);
  const { movies } = useMovies();

  const { data, error, isFetching, refetch } = useApiQuery<Movie[]>({
    path: MOVIE_LOOKUP_PATH,
    queryParams: { term: query },
    queryOptions: {
      enabled: !!query,
      retry: false,
      staleTime: 5 * 60 * 1000,
      refetchOnWindowFocus: false,
    },
  });

  // The lookup can be older than the library, a movie can be added since
  const libraryIds = useMemo(
    () => new Map(movies.map((movie) => [movie.tpdbId, movie.id])),
    [movies]
  );

  const handleSelect = useCallback((movie: Movie) => {
    setSelected(movie);
    setIsModalOpen(true);
  }, []);

  const handleModalClose = useCallback(() => {
    setIsModalOpen(false);
  }, []);

  const handleRetryPress = useCallback(() => {
    refetch();
  }, [refetch]);

  const hasQuery = !!trimmed && !!query;
  const isLoading = !!trimmed && (isFetching || trimmed !== query);
  const isKeyMissing = error?.statusCode === 400;
  const results = (hasQuery && !error && data) || NO_RESULTS;
  const activeCount = countActive(filter);

  const index = useMemo(() => buildIndex(results), [results]);
  const { matches, counts } = useMemo(
    () => applyFilter(index.items, filter),
    [index, filter]
  );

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

  const handleClearFilters = useCallback(() => {
    setFilter(EMPTY_FILTER);
    focusFilterButton();
  }, [focusFilterButton]);

  return (
    <PageContent title={translate('AddMovie')}>
      <PageContentBody>
        <div className={styles.search}>
          <MovieSearchField
            value={term}
            label={translate('AddMovieSearchPlaceholder')}
            autoFocus={true}
            onChange={setTerm}
          />

          {results.length || activeCount ? (
            <MovieFilterButton
              ref={filterButtonRef}
              activeCount={activeCount}
              isOpen={isFilterOpen}
              onPress={handleFilterOpen}
            />
          ) : null}
        </div>

        <MovieFilterChips
          filter={filter}
          onEmpty={focusFilterButton}
          onChange={setFilter}
        />

        {results.length ? (
          <div className={styles.summary} role="status">
            {activeCount
              ? translate('FilteredResults', {
                  shown: matches.length.toLocaleString(),
                  total: results.length.toLocaleString(),
                })
              : translate(
                  results.length === 1
                    ? 'AddMovieResultCountOne'
                    : 'AddMovieResultCount',
                  { count: results.length.toLocaleString() }
                )}
          </div>
        ) : null}

        {trimmed ? null : (
          <div className={styles.message}>
            <h2 className={styles.messageTitle}>
              {translate('AddMovieIntro')}
            </h2>
            <p>{translate('AddMovieIntroHelp')}</p>
          </div>
        )}

        {isLoading && !results.length ? <LoadingIndicator /> : null}

        {hasQuery && !isLoading && isKeyMissing ? (
          <div className={styles.message} role="alert">
            <h2 className={styles.messageTitle}>
              {translate('AddMovieKeyMissing')}
            </h2>
            <p>{translate('AddMovieKeyMissingHelp')}</p>
            {describeApiError(error) ? (
              <p className={styles.serverMessage}>{describeApiError(error)}</p>
            ) : null}
            <Button kind={kinds.PRIMARY} to={METADATA_SOURCE_PATH}>
              <Icon name={icons.SETTINGS} />{' '}
              {translate('AddMovieOpenMetadataSource')}
            </Button>
          </div>
        ) : null}

        {hasQuery && !isLoading && error && !isKeyMissing ? (
          <div className={styles.message} role="alert">
            <h2 className={styles.messageTitle}>
              {translate('AddMovieLookupError')}
            </h2>
            <p>
              {describeApiError(error) || translate('AddMovieLookupErrorHelp')}
            </p>
            <Button kind={kinds.PRIMARY} onPress={handleRetryPress}>
              {translate('TryAgain')}
            </Button>
          </div>
        ) : null}

        {hasQuery && !isLoading && !error && !results.length ? (
          <div className={styles.message}>
            <h2 className={styles.messageTitle}>
              {translate('AddMovieNoResults', { term: query })}
            </h2>
            <p>{translate('AddMovieNoResultsHelp')}</p>
          </div>
        ) : null}

        {results.length && !matches.length ? (
          <div className={styles.message}>
            <h2 className={styles.messageTitle}>
              {translate('AddMovieAllFiltered')}
            </h2>
            <p>
              {translate('AddMovieAllFilteredHelp', {
                count: results.length.toLocaleString(),
              })}
            </p>
            <Button kind={kinds.PRIMARY} onPress={handleClearFilters}>
              {translate('MovieFilterClear')}
            </Button>
          </div>
        ) : null}

        {matches.length ? (
          <div className={styles.results} aria-busy={isLoading}>
            {matches.map((movie) => (
              <AddMovieResult
                key={movie.tpdbId}
                movie={movie}
                libraryId={
                  libraryIds.get(movie.tpdbId) ??
                  (movie.inLibrary ? movie.id : undefined)
                }
                onSelect={handleSelect}
              />
            ))}
          </div>
        ) : null}
      </PageContentBody>

      <MovieFilterPanel
        isOpen={isFilterOpen}
        filter={filter}
        index={index}
        counts={counts}
        resultCount={matches.length}
        groups={GROUPS}
        noGenresMessage={translate('MovieFilterNoGenresFound')}
        onChange={setFilter}
        onClose={handleFilterClose}
      />

      {selected ? (
        <AddMovieModal
          key={selected.tpdbId}
          isOpen={isModalOpen}
          movie={selected}
          onModalClose={handleModalClose}
        />
      ) : null}
    </PageContent>
  );
}

export default AddMovie;
