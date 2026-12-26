import classNames from 'classnames';
import React, { useCallback, useMemo, useState } from 'react';
import Icon from 'Components/Icon';
import { icons } from 'Helpers/Props';
import { MovieImage } from './Movie';
import styles from './MoviePoster.css';

interface MoviePosterProps {
  className?: string;
  title: string;
  images?: MovieImage[];
  isLarge?: boolean;
}

export function getPosterUrls(images: MovieImage[] = []) {
  return ['poster', 'screenshot'].reduce<string[]>((acc, coverType) => {
    images
      .filter((image) => image.coverType === coverType)
      .forEach(({ url, remoteUrl }) => {
        [url, remoteUrl].forEach((candidate) => {
          if (candidate && !acc.includes(candidate)) {
            acc.push(candidate);
          }
        });
      });

    return acc;
  }, []);
}

/**
 * A 2:3 poster. Falls back from the local poster to the remote one, then to a
 * screenshot, and finally to a title card.
 */
function MoviePoster({ className, title, images, isLarge }: MoviePosterProps) {
  const urls = useMemo(() => getPosterUrls(images), [images]);
  const [failed, setFailed] = useState<string[]>([]);
  const url = urls.find((u) => !failed.includes(u));

  const handleError = useCallback(() => {
    if (url) {
      setFailed((current) => [...current, url]);
    }
  }, [url]);

  return (
    <div className={classNames(styles.poster, className)}>
      {url ? (
        <img
          key={url}
          className={styles.image}
          src={url}
          alt=""
          loading="lazy"
          decoding="async"
          referrerPolicy="no-referrer"
          onError={handleError}
        />
      ) : (
        <div
          className={classNames(styles.fallback, isLarge && styles.large)}
          aria-hidden={true}
        >
          <Icon
            className={styles.fallbackIcon}
            name={icons.MOVIES}
            size={isLarge ? 30 : 22}
          />
          <span className={styles.fallbackTitle}>{title}</span>
        </div>
      )}
    </div>
  );
}

export default MoviePoster;
