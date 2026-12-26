import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useMemo, useState } from 'react';
import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import { icons, inputTypes, kinds, sizes } from 'Helpers/Props';
import Movie from 'Movies/Movie';
import { describeApiError } from 'Movies/movieErrors';
import MoviePoster from 'Movies/MoviePoster';
import { MOVIE_LOOKUP_PATH, MOVIES_PATH } from 'Movies/useMovies';
import { InputChanged } from 'typings/inputs';
import translate from 'Utilities/String/translate';
import styles from './AddMovieModalContent.css';

const STORAGE_KEY = 'whisparr.addMovie.options';

interface AddMovieOptions {
  rootFolderPath: string;
  qualityProfileId: number;
  monitored: boolean;
  searchForMovie: boolean;
}

interface AddMovieRequest extends AddMovieOptions {
  tpdbId: number;
}

export interface AddMovieModalContentProps {
  movie: Movie;
  onModalClose: () => void;
}

function loadOptions(): Partial<AddMovieOptions> {
  try {
    return JSON.parse(
      window.localStorage.getItem(STORAGE_KEY) ?? '{}'
    ) as Partial<AddMovieOptions>;
  } catch {
    return {};
  }
}

function AddMovieModalContent({
  movie,
  onModalClose,
}: AddMovieModalContentProps) {
  const { tpdbId, title, year, studioTitle, studioTpdbId, images } = movie;

  const queryClient = useQueryClient();
  const siteDefaults = useSelector(
    (state: AppState) => state.addSeries.defaults
  );
  const series = useSelector((state: AppState) => state.series.items);

  // A movie goes in the folder of its studio, so there is nothing to choose
  // when the studio is there already
  const studio = useMemo(
    () => series.find((s) => !!studioTpdbId && s.tvdbId === studioTpdbId),
    [series, studioTpdbId]
  );

  const [options, setOptions] = useState<AddMovieOptions>(() => ({
    rootFolderPath: siteDefaults.rootFolderPath,
    qualityProfileId: siteDefaults.qualityProfileId,
    monitored: true,
    searchForMovie: false,
    ...loadOptions(),
  }));

  const { mutate, isPending, error } = useApiMutation<Movie, AddMovieRequest>({
    path: MOVIES_PATH,
    method: 'POST',
    mutationOptions: {
      onSuccess: (added) => {
        try {
          window.localStorage.setItem(STORAGE_KEY, JSON.stringify(options));
        } catch {
          // Private mode or storage full, the choices just won't be remembered
        }

        queryClient.setQueryData<Movie[]>([MOVIES_PATH], (current) =>
          current
            ? [...current.filter((m) => m.id !== added.id), added]
            : current
        );
        queryClient.invalidateQueries({ queryKey: [MOVIES_PATH] });
        queryClient.invalidateQueries({ queryKey: [MOVIE_LOOKUP_PATH] });
        onModalClose();
      },
      onError: ({ statusCode }) => {
        // Already there, so the list we have is out of date
        if (statusCode === 409) {
          queryClient.invalidateQueries({ queryKey: [MOVIES_PATH] });
        }
      },
    },
  });

  const handleInputChange = useCallback(
    ({ name, value }: InputChanged<unknown>) => {
      setOptions((current) => ({ ...current, [name]: value }));
    },
    []
  );

  const handleAddPress = useCallback(() => {
    // The studio decides where the movie goes and in what quality
    mutate({
      tpdbId,
      ...options,
      ...(studio
        ? {
            rootFolderPath: studio.rootFolderPath || options.rootFolderPath,
            qualityProfileId: studio.qualityProfileId,
          }
        : {}),
    });
  }, [tpdbId, options, studio, mutate]);

  const canAdd =
    !!studio || (!!options.rootFolderPath && !!options.qualityProfileId);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{translate('AddMovieWithTitle', { title })}</ModalHeader>

      <ModalBody>
        <div className={styles.movie}>
          <MoviePoster title={title} images={images} />

          <div className={styles.about}>
            <div className={styles.title}>{title}</div>
            <div className={styles.meta}>
              {studioTitle ? <span>{studioTitle}</span> : null}
              {year ? <span>{year}</span> : null}
            </div>

            {studio ? null : (
              <p className={styles.note}>
                {translate('AddMovieStudioIsNew', {
                  studio: studioTitle ?? translate('Studio'),
                })}
              </p>
            )}
          </div>

          {studio ? (
            <div className={styles.studio}>
              <Icon name={icons.FOLDER} />
              <div>
                {translate('AddMovieStudioInLibrary', {
                  studio: studio.title,
                })}
                <div className={styles.path}>{studio.path}</div>
              </div>
            </div>
          ) : null}
        </div>

        {studio ? null : (
          <>
            <FormGroup size={sizes.MEDIUM}>
              <FormLabel size={sizes.SMALL}>
                {translate('RootFolder')}
              </FormLabel>
              <FormInputGroup
                type={inputTypes.ROOT_FOLDER_SELECT}
                name="rootFolderPath"
                value={options.rootFolderPath}
                includeMissingValue={false}
                onChange={handleInputChange}
              />
            </FormGroup>

            <FormGroup size={sizes.MEDIUM}>
              <FormLabel size={sizes.SMALL}>
                {translate('QualityProfile')}
              </FormLabel>
              <FormInputGroup
                type={inputTypes.QUALITY_PROFILE_SELECT}
                name="qualityProfileId"
                value={options.qualityProfileId}
                onChange={handleInputChange}
              />
            </FormGroup>
          </>
        )}

        <FormGroup size={sizes.MEDIUM}>
          <FormLabel size={sizes.SMALL}>{translate('Monitored')}</FormLabel>
          <FormInputGroup
            type={inputTypes.CHECK}
            name="monitored"
            value={options.monitored}
            helpText={translate('MovieMonitoredHelpText')}
            onChange={handleInputChange}
          />
        </FormGroup>

        <FormGroup size={sizes.MEDIUM}>
          <FormLabel size={sizes.SMALL}>
            {translate('AddMovieSearchNow')}
          </FormLabel>
          <FormInputGroup
            type={inputTypes.CHECK}
            name="searchForMovie"
            value={options.searchForMovie}
            helpText={translate('AddMovieSearchNowHelpText')}
            onChange={handleInputChange}
          />
        </FormGroup>

        {error ? (
          <Alert kind={kinds.DANGER}>
            {describeApiError(error) || translate('AddMovieError')}
          </Alert>
        ) : null}
      </ModalBody>

      <ModalFooter>
        <Button onPress={onModalClose}>{translate('Cancel')}</Button>
        <SpinnerButton
          kind={kinds.PRIMARY}
          isSpinning={isPending}
          isDisabled={!canAdd}
          onPress={handleAddPress}
        >
          {translate('AddMovie')}
        </SpinnerButton>
      </ModalFooter>
    </ModalContent>
  );
}

export default AddMovieModalContent;
