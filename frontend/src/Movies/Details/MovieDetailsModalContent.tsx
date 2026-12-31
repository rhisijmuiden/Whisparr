import { useQueryClient } from '@tanstack/react-query';
import moment from 'moment';
import React, { useCallback, useEffect, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import { EPISODE_SEARCH } from 'Commands/commandNames';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { icons, kinds } from 'Helpers/Props';
import { getLanguageName } from 'Movies/Filter/movieFilter';
import Movie from 'Movies/Movie';
import MoviePoster, { getPosterUrls } from 'Movies/MoviePoster';
import { MOVIES_PATH } from 'Movies/useMovies';
import { executeCommand } from 'Store/Actions/commandActions';
import createExecutingCommandsSelector from 'Store/Selectors/createExecutingCommandsSelector';
import createUISettingsSelector from 'Store/Selectors/createUISettingsSelector';
import formatBytes from 'Utilities/Number/formatBytes';
import formatRuntime from 'Utilities/Number/formatRuntime';
import translate from 'Utilities/String/translate';
import DeleteMovieModal from './DeleteMovieModal';
import GenreList from './GenreList';
import MovieInteractiveSearchModal from './MovieInteractiveSearchModal';
import PerformerList from './PerformerList';
import styles from './MovieDetailsModalContent.css';

interface MovieDetailsModalContentProps {
  movie: Movie;
  isSavingMonitored: boolean;
  monitorError: string | null;
  onToggleMonitored: (id: number, monitored: boolean) => void;
  onGenrePress: (genre: string) => void;
  onModalClose: () => void;
}

function MovieDetailsModalContent({
  movie,
  isSavingMonitored,
  monitorError,
  onToggleMonitored,
  onGenrePress,
  onModalClose,
}: MovieDetailsModalContentProps) {
  const {
    id,
    title,
    year,
    releaseDate,
    runtime,
    overview,
    studioId,
    studioTitle,
    studioTitleSlug,
    performers = [],
    genres,
    languages,
    languageSource,
    images,
    monitored,
    hasFile,
    path,
    sizeOnDisk,
    qualityName,
  } = movie;

  const dispatch = useDispatch();
  const queryClient = useQueryClient();
  const { shortDateFormat } = useSelector(createUISettingsSelector());
  const [backdrop] = getPosterUrls(images);

  const [isInteractiveOpen, openInteractive, closeInteractive] =
    useModalOpenState(false);
  const [isDeleteOpen, openDelete, closeDelete] = useModalOpenState(false);
  const [searchState, setSearchState] = useState<
    'idle' | 'searching' | 'finished'
  >('idle');

  const isSearching = useSelector(createExecutingCommandsSelector()).some(
    ({ name, body }) => {
      const { episodeIds = [] } = body;

      return name === EPISODE_SEARCH && episodeIds.includes(id);
    }
  );

  const wasSearching = usePrevious(isSearching);

  useEffect(() => {
    if (wasSearching && !isSearching) {
      setSearchState('finished');
    }
  }, [wasSearching, isSearching]);

  const handleSearchPress = useCallback(() => {
    setSearchState('searching');
    dispatch(executeCommand({ name: EPISODE_SEARCH, episodeIds: [id] }));
  }, [id, dispatch]);

  const handleMonitorPress = useCallback(() => {
    onToggleMonitored(id, !monitored);
  }, [id, monitored, onToggleMonitored]);

  const handleDeleted = useCallback(() => {
    closeDelete();
    onModalClose();

    queryClient.setQueryData<Movie[]>([MOVIES_PATH], (current) =>
      current?.filter((m) => m.id !== id)
    );
    queryClient.invalidateQueries({ queryKey: [MOVIES_PATH] });
  }, [id, queryClient, closeDelete, onModalClose]);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>
        {title}
        {year ? <span className={styles.headerYear}>{year}</span> : null}
      </ModalHeader>

      <ModalBody innerClassName={styles.body}>
        {backdrop ? (
          <div className={styles.backdrop} aria-hidden={true}>
            <img src={backdrop} alt="" referrerPolicy="no-referrer" />
          </div>
        ) : null}

        <div className={styles.columns}>
          <MoviePoster
            className={styles.poster}
            title={title}
            images={images}
            isLarge={true}
          />

          <div className={styles.info}>
            <div className={styles.actions}>
              <SpinnerButton
                kind={kinds.PRIMARY}
                isSpinning={isSearching}
                onPress={handleSearchPress}
              >
                <Icon name={icons.SEARCH} /> {translate('AutomaticSearch')}
              </SpinnerButton>

              <Button onPress={openInteractive}>
                <Icon name={icons.INTERACTIVE} />{' '}
                {translate('InteractiveSearch')}
              </Button>

              <Button
                aria-pressed={monitored}
                isDisabled={isSavingMonitored}
                title={translate('MovieMonitoredHelpText')}
                onPress={handleMonitorPress}
              >
                <Icon
                  className={monitored ? styles.monitored : undefined}
                  name={monitored ? icons.MONITORED : icons.UNMONITORED}
                />{' '}
                {translate(monitored ? 'Monitored' : 'Unmonitored')}
              </Button>
            </div>

            {searchState === 'idle' ? null : (
              <div className={styles.searchStatus} role="status">
                {searchState === 'searching' ? (
                  translate('MovieSearching')
                ) : (
                  <>
                    {translate('MovieSearchFinished')}{' '}
                    <Link className={styles.inlineLink} to="/activity/queue">
                      {translate('MovieOpenQueue')}
                    </Link>
                  </>
                )}
              </div>
            )}

            {monitorError ? (
              <Alert kind={kinds.DANGER}>{monitorError}</Alert>
            ) : null}

            <dl className={styles.facts}>
              {studioTitle ? (
                <div>
                  <dt>{translate('Studio')}</dt>
                  <dd>
                    {studioTitleSlug ? (
                      <Link
                        className={styles.inlineLink}
                        to={`/site/${studioTitleSlug}`}
                      >
                        {studioTitle}
                      </Link>
                    ) : (
                      studioTitle
                    )}
                  </dd>
                </div>
              ) : null}

              {releaseDate ? (
                <div>
                  <dt>{translate('Released')}</dt>
                  <dd>{moment(releaseDate).format(shortDateFormat)}</dd>
                </div>
              ) : null}

              {runtime ? (
                <div>
                  <dt>{translate('Runtime')}</dt>
                  <dd>{formatRuntime(runtime)}</dd>
                </div>
              ) : null}

              {languages?.length ? (
                <div>
                  <dt>
                    {translate(
                      languages.length === 1 ? 'Language' : 'Languages'
                    )}
                  </dt>
                  <dd>
                    {languages.map(getLanguageName).join(', ')}
                    {languageSource === 'studio' ? (
                      <span className={styles.factNote}>
                        {translate('MovieLanguageFromStudio')}
                      </span>
                    ) : null}
                  </dd>
                </div>
              ) : null}
            </dl>

            {overview ? <p className={styles.overview}>{overview}</p> : null}

            {genres?.length ? (
              <section>
                <h3 className={styles.sectionTitle}>{translate('Genres')}</h3>
                <GenreList genres={genres} onGenrePress={onGenrePress} />
              </section>
            ) : null}

            {performers.length ? (
              <section>
                <h3 className={styles.sectionTitle}>
                  {translate('Performers')}
                </h3>
                <PerformerList performers={performers} />
              </section>
            ) : null}

            <section>
              <h3 className={styles.sectionTitle}>{translate('File')}</h3>

              {hasFile ? (
                <div className={styles.file}>
                  <Icon
                    className={styles.available}
                    name={icons.CHECK_CIRCLE}
                    size={16}
                  />
                  <div className={styles.fileInfo}>
                    <div className={styles.fileFacts}>
                      {qualityName ? <strong>{qualityName}</strong> : null}
                      <span>{formatBytes(sizeOnDisk ?? 0)}</span>
                    </div>
                    {path ? <div className={styles.path}>{path}</div> : null}
                  </div>
                </div>
              ) : (
                <div className={styles.file}>
                  <Icon
                    className={styles.missing}
                    name={icons.MISSING}
                    size={16}
                  />
                  <div className={styles.fileInfo}>
                    {translate(
                      monitored ? 'MovieMissingMonitored' : 'MovieMissing'
                    )}
                  </div>
                </div>
              )}
            </section>
          </div>
        </div>
      </ModalBody>

      <ModalFooter className={styles.footer}>
        <Button kind={kinds.DANGER} onPress={openDelete}>
          <Icon name={icons.DELETE} /> {translate('DeleteMovie')}
        </Button>

        <Button onPress={onModalClose}>{translate('Close')}</Button>
      </ModalFooter>

      <MovieInteractiveSearchModal
        isOpen={isInteractiveOpen}
        movieId={id}
        studioId={studioId ?? 0}
        title={title}
        onModalClose={closeInteractive}
      />

      <DeleteMovieModal
        isOpen={isDeleteOpen}
        movie={movie}
        onDeleted={handleDeleted}
        onModalClose={closeDelete}
      />
    </ModalContent>
  );
}

export default MovieDetailsModalContent;
