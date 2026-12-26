import { throttle } from 'lodash';
import React, {
  RefObject,
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from 'react';
import { FixedSizeGrid as Grid, GridChildComponentProps } from 'react-window';
import useMeasure from 'Helpers/Hooks/useMeasure';
import Movie from './Movie';
import MovieCard from './MovieCard';

const TARGET_WIDTH = 196;
const TARGET_WIDTH_SMALL_SCREEN = 160;
const GUTTER = 20;
const GUTTER_SMALL_SCREEN = 12;

// Title and studio line below the poster
const TEXT_HEIGHT = 48;
const ROW_GAP = 22;

interface CellItemData {
  columnCount: number;
  gutter: number;
  movies: Movie[];
  savingId: number | null;
  onOpen: (id: number) => void;
  onToggleMonitored: (id: number, monitored: boolean) => void;
}

interface MovieGridProps {
  movies: Movie[];
  savingId: number | null;
  scrollerRef: RefObject<HTMLElement>;
  isSmallScreen: boolean;
  onOpen: (id: number) => void;
  onToggleMonitored: (id: number, monitored: boolean) => void;
}

function getItemKey({
  columnIndex,
  rowIndex,
  data,
}: {
  columnIndex: number;
  rowIndex: number;
  data: CellItemData;
}) {
  const index = rowIndex * data.columnCount + columnIndex;

  return data.movies[index]?.id ?? `empty-${index}`;
}

function Cell({
  columnIndex,
  rowIndex,
  style,
  data,
}: GridChildComponentProps<CellItemData>) {
  const { columnCount, gutter, movies, savingId, onOpen, onToggleMonitored } =
    data;
  const movie = movies[rowIndex * columnCount + columnIndex];

  if (!movie) {
    return null;
  }

  return (
    <div style={{ ...style, paddingRight: gutter }}>
      <MovieCard
        movie={movie}
        isSaving={savingId === movie.id}
        onOpen={onOpen}
        onToggleMonitored={onToggleMonitored}
      />
    </div>
  );
}

/**
 * Only the rows near the screen are in the page, so a library with thousands
 * of movies scrolls as well as a small one. The page itself does the scrolling,
 * the grid just follows its position.
 */
function MovieGrid({
  movies,
  savingId,
  scrollerRef,
  isSmallScreen,
  onOpen,
  onToggleMonitored,
}: MovieGridProps) {
  const gridRef = useRef<Grid>(null);
  const containerRef = useRef<HTMLDivElement | null>(null);
  const [measureRef, { width }] = useMeasure();
  const [height, setHeight] = useState(window.innerHeight);

  const gutter = isSmallScreen ? GUTTER_SMALL_SCREEN : GUTTER;
  const targetWidth = isSmallScreen ? TARGET_WIDTH_SMALL_SCREEN : TARGET_WIDTH;

  // The last column has a gutter as well, it falls outside the container
  const totalWidth = width + gutter;
  const columnCount = Math.max(Math.round(totalWidth / targetWidth), 2);
  const columnWidth = totalWidth / columnCount;
  const rowHeight =
    Math.ceil((columnWidth - gutter) * 1.5) + TEXT_HEIGHT + ROW_GAP;

  const setRefs = useCallback(
    (element: HTMLDivElement | null) => {
      containerRef.current = element;
      measureRef(element);
    },
    [measureRef]
  );

  const syncScroll = useCallback(() => {
    const container = containerRef.current;

    if (!container) {
      return;
    }

    const viewTop = isSmallScreen
      ? 0
      : scrollerRef.current?.getBoundingClientRect().top ?? 0;

    gridRef.current?.scrollTo({
      scrollLeft: 0,
      scrollTop: Math.max(viewTop - container.getBoundingClientRect().top, 0),
    });
  }, [isSmallScreen, scrollerRef]);

  useEffect(() => {
    const target = isSmallScreen ? window : scrollerRef.current;
    const handleScroll = throttle(syncScroll, 10);

    const handleResize = () => {
      setHeight(window.innerHeight);
    };

    target?.addEventListener('scroll', handleScroll, { passive: true });
    window.addEventListener('resize', handleResize);

    return () => {
      handleScroll.cancel();
      target?.removeEventListener('scroll', handleScroll);
      window.removeEventListener('resize', handleResize);
    };
  }, [isSmallScreen, scrollerRef, syncScroll]);

  // A filter can shorten the page without a scroll event
  useLayoutEffect(syncScroll, [syncScroll, movies, width, height]);

  const itemData = useMemo(
    () => ({
      columnCount,
      gutter,
      movies,
      savingId,
      onOpen,
      onToggleMonitored,
    }),
    [columnCount, gutter, movies, savingId, onOpen, onToggleMonitored]
  );

  return (
    <div ref={setRefs}>
      {width ? (
        <Grid<CellItemData>
          ref={gridRef}
          style={{ width: '100%', height: '100%', overflow: 'visible' }}
          width={totalWidth}
          height={height}
          columnCount={columnCount}
          columnWidth={columnWidth}
          rowCount={Math.ceil(movies.length / columnCount)}
          rowHeight={rowHeight}
          overscanRowCount={2}
          itemKey={getItemKey}
          itemData={itemData}
        >
          {Cell}
        </Grid>
      ) : null}
    </div>
  );
}

export default MovieGrid;
