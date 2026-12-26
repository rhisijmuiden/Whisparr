import React, { useCallback, useState } from 'react';
import { MoviePerformer } from 'Movies/Movie';
import styles from './PerformerList.css';

function getInitials(name: string) {
  const words = name.split(/\s+/).filter(Boolean);
  const last = words.length > 1 ? words[words.length - 1] : '';

  return `${words[0]?.charAt(0) ?? ''}${last.charAt(0)}`.toUpperCase();
}

function Performer({ name, image }: MoviePerformer) {
  const [hasFailed, setHasFailed] = useState(false);

  const handleError = useCallback(() => {
    setHasFailed(true);
  }, []);

  return (
    <li className={styles.performer}>
      {image && !hasFailed ? (
        <img
          className={styles.image}
          src={image}
          alt=""
          loading="lazy"
          referrerPolicy="no-referrer"
          onError={handleError}
        />
      ) : (
        <span className={styles.image} aria-hidden={true}>
          {getInitials(name)}
        </span>
      )}
      <span className={styles.name}>{name}</span>
    </li>
  );
}

function PerformerList({ performers }: { performers: MoviePerformer[] }) {
  return (
    <ul className={styles.list}>
      {performers.map((performer) => (
        <Performer key={performer.name} {...performer} />
      ))}
    </ul>
  );
}

export default PerformerList;
