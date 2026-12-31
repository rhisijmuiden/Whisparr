import React, {
  ChangeEvent,
  KeyboardEvent,
  useCallback,
  useEffect,
  useRef,
  useState,
} from 'react';
import translate from 'Utilities/String/translate';
import { getGroupLabel } from './filterLabels';
import { FilterRange, RangeGroup } from './movieFilter';
import styles from './MovieFilterRange.css';

const TYPING_DELAY = 500;

interface RangeInputProps {
  name: string;
  label: string;
  accessibleLabel: string;
  value: number | null;
  placeholder?: number | null;
  // Shorter numbers are still being typed
  minLength: number;
  maxLength: number;
  onChange: (value: number | null) => void;
}

function RangeInput({
  name,
  label,
  accessibleLabel,
  value,
  placeholder,
  minLength,
  maxLength,
  onChange,
}: RangeInputProps) {
  const [text, setText] = useState(value == null ? '' : String(value));
  const timeout = useRef<number>();

  // Cleared or changed from the outside
  useEffect(() => {
    setText((current) => {
      const isSame = (current ? Number(current) : null) === value;

      if (isSame) {
        return current;
      }

      return value == null ? '' : String(value);
    });
  }, [value]);

  useEffect(() => () => window.clearTimeout(timeout.current), []);

  const commit = useCallback(
    (next: string) => {
      window.clearTimeout(timeout.current);

      if (!next || next.length >= minLength) {
        onChange(next ? Number(next) : null);
      }
    },
    [minLength, onChange]
  );

  const handleChange = useCallback(
    (event: ChangeEvent<HTMLInputElement>) => {
      const next = event.target.value.replace(/\D/g, '');

      setText(next);
      window.clearTimeout(timeout.current);
      timeout.current = window.setTimeout(() => commit(next), TYPING_DELAY);
    },
    [commit]
  );

  const handleBlur = useCallback(() => {
    if (text && text.length < minLength) {
      window.clearTimeout(timeout.current);
      setText(value == null ? '' : String(value));
      return;
    }

    commit(text);
  }, [text, value, minLength, commit]);

  const handleKeyDown = useCallback(
    (event: KeyboardEvent) => {
      if (event.key === 'Enter') {
        commit(text);
      }
    },
    [text, commit]
  );

  return (
    <label className={styles.field}>
      <span className={styles.label}>{label}</span>
      <input
        className={styles.input}
        type="text"
        inputMode="numeric"
        name={name}
        value={text}
        placeholder={placeholder == null ? undefined : String(placeholder)}
        aria-label={accessibleLabel}
        autoComplete="off"
        maxLength={maxLength}
        onBlur={handleBlur}
        onChange={handleChange}
        onKeyDown={handleKeyDown}
      />
    </label>
  );
}

interface MovieFilterRangeProps {
  group: RangeGroup;
  range: FilterRange;
  bounds: FilterRange;
  onChange: (group: RangeGroup, range: FilterRange) => void;
}

function MovieFilterRange({
  group,
  range,
  bounds,
  onChange,
}: MovieFilterRangeProps) {
  const isYear = group === 'year';
  const label = isYear
    ? getGroupLabel(group)
    : translate('MovieFilterLengthMinutes');

  const { from, to } = range;

  const handleFromChange = useCallback(
    (value: number | null) => {
      if (value !== from) {
        onChange(group, { from: value, to });
      }
    },
    [group, from, to, onChange]
  );

  const handleToChange = useCallback(
    (value: number | null) => {
      if (value !== to) {
        onChange(group, { from, to: value });
      }
    },
    [group, from, to, onChange]
  );

  const inputProps = {
    minLength: isYear ? 4 : 1,
    maxLength: 4,
  };

  return (
    <fieldset className={styles.range}>
      <legend className={styles.legend}>{label}</legend>

      <div className={styles.fields}>
        <RangeInput
          {...inputProps}
          name={`${group}From`}
          label={translate('From')}
          accessibleLabel={`${label}: ${translate('From')}`}
          value={from}
          placeholder={bounds.from}
          onChange={handleFromChange}
        />
        <RangeInput
          {...inputProps}
          name={`${group}To`}
          label={translate('MovieFilterTo')}
          accessibleLabel={`${label}: ${translate('MovieFilterTo')}`}
          value={to}
          placeholder={bounds.to}
          onChange={handleToChange}
        />
      </div>
    </fieldset>
  );
}

export default MovieFilterRange;
