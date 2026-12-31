import React, { useCallback, useRef, useState } from 'react';
import translate from 'Utilities/String/translate';
import styles from './GenreList.css';

const MAX_GENRES = 14;

interface GenreListProps {
  genres: string[];
  onGenrePress: (genre: string) => void;
}

function GenreList({ genres, onGenrePress }: GenreListProps) {
  const [isExpanded, setIsExpanded] = useState(false);
  const listRef = useRef<HTMLUListElement>(null);

  const handleExpandPress = useCallback(() => {
    setIsExpanded(true);

    // The pressed button disappears, go on with the first new genre
    window.setTimeout(() => {
      listRef.current
        ?.querySelectorAll<HTMLElement>('button')
        [MAX_GENRES]?.focus();
    });
  }, []);

  // One more genre takes less room than the button to show it
  const isCut = !isExpanded && genres.length > MAX_GENRES + 1;
  const shown = isCut ? genres.slice(0, MAX_GENRES) : genres;

  return (
    <ul ref={listRef} className={styles.list}>
      {shown.map((genre) => {
        const label = translate('MovieGenreShowMovies', { genre });

        return (
          <li key={genre}>
            <button
              type="button"
              className={styles.genre}
              title={label}
              aria-label={label}
              onClick={() => onGenrePress(genre)}
            >
              {genre}
            </button>
          </li>
        );
      })}

      {isCut ? (
        <li>
          <button
            type="button"
            className={styles.more}
            onClick={handleExpandPress}
          >
            {translate('MovieGenresShowAll', { count: genres.length })}
          </button>
        </li>
      ) : null}
    </ul>
  );
}

export default GenreList;
