import React, { useCallback } from 'react';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import { icons, kinds } from 'Helpers/Props';
import Movie from 'Movies/Movie';
import MoviePoster from 'Movies/MoviePoster';
import formatRuntime from 'Utilities/Number/formatRuntime';
import translate from 'Utilities/String/translate';
import styles from './AddMovieResult.css';

const MAX_PERFORMERS = 4;

interface AddMovieResultProps {
  movie: Movie;
  libraryId?: number;
  onSelect: (movie: Movie) => void;
}

function AddMovieResult({ movie, libraryId, onSelect }: AddMovieResultProps) {
  const {
    title,
    year,
    runtime,
    studioTitle,
    performers = [],
    overview,
    images,
  } = movie;

  const handlePress = useCallback(() => {
    onSelect(movie);
  }, [movie, onSelect]);

  const names = performers.map((p) => p.name);
  const hidden = names.length - MAX_PERFORMERS;

  return (
    <article className={styles.result}>
      <MoviePoster className={styles.poster} title={title} images={images} />

      <div className={styles.info}>
        <h3 className={styles.title}>{title}</h3>

        <div className={styles.meta}>
          {studioTitle ? (
            <span className={styles.studio}>{studioTitle}</span>
          ) : null}
          {year ? <span>{year}</span> : null}
          {runtime ? <span>{formatRuntime(runtime)}</span> : null}
        </div>

        {names.length ? (
          <div className={styles.performers} title={names.join(', ')}>
            {names.slice(0, MAX_PERFORMERS).join(', ')}
            {hidden > 0
              ? ` ${translate('AddMovieMorePerformers', { count: hidden })}`
              : null}
          </div>
        ) : null}

        {overview ? <p className={styles.overview}>{overview}</p> : null}

        <div className={styles.actions}>
          {libraryId == null ? (
            <Button
              kind={kinds.PRIMARY}
              aria-label={translate('AddMovieWithTitle', { title })}
              onPress={handlePress}
            >
              <Icon name={icons.ADD} /> {translate('Add')}
            </Button>
          ) : (
            <>
              <span className={styles.inLibrary}>
                <Icon
                  className={styles.inLibraryIcon}
                  name={icons.CHECK_CIRCLE}
                />{' '}
                {translate('InLibrary')}
              </span>
              <Button
                aria-label={translate('MovieOpenWithTitle', { title })}
                to={`/movies?movie=${libraryId}`}
              >
                {translate('MovieOpen')}
              </Button>
            </>
          )}
        </div>
      </div>
    </article>
  );
}

export default AddMovieResult;
