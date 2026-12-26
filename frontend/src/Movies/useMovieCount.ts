import { useMemo } from 'react';
import useMovies from './useMovies';

// How many movies go along when these sites are deleted
function useMovieCount(seriesIds: number[]) {
  const { movies } = useMovies();

  return useMemo(() => {
    const ids = new Set(seriesIds);

    return movies.filter((m) => m.studioId && ids.has(m.studioId)).length;
  }, [movies, seriesIds]);
}

export default useMovieCount;
