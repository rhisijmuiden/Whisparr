import React, { ChangeEvent, useCallback, useRef } from 'react';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './MovieSearchField.css';

interface MovieSearchFieldProps {
  value: string;
  label: string;
  autoFocus?: boolean;
  onChange: (value: string) => void;
}

function MovieSearchField({
  value,
  label,
  autoFocus,
  onChange,
}: MovieSearchFieldProps) {
  const inputRef = useRef<HTMLInputElement>(null);

  const handleChange = useCallback(
    (event: ChangeEvent<HTMLInputElement>) => {
      onChange(event.target.value);
    },
    [onChange]
  );

  const handleClearPress = useCallback(() => {
    onChange('');
    inputRef.current?.focus();
  }, [onChange]);

  return (
    <div className={styles.container}>
      <Icon className={styles.icon} name={icons.SEARCH} size={15} />

      <input
        ref={inputRef}
        className={styles.input}
        type="text"
        name="movieSearch"
        value={value}
        placeholder={label}
        aria-label={label}
        autoComplete="off"
        spellCheck={false}
        autoFocus={autoFocus}
        onChange={handleChange}
      />

      {value ? (
        <Link
          className={styles.clear}
          title={translate('MovieClearSearch')}
          aria-label={translate('MovieClearSearch')}
          onPress={handleClearPress}
        >
          <Icon name={icons.REMOVE} size={15} />
        </Link>
      ) : null}
    </div>
  );
}

export default MovieSearchField;
