import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useState } from 'react';
import requestApi, { apiHeaders } from 'AutoImport/requestApi';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import Movie from './Movie';

export const MOVIES_PATH = '/movie';
export const MOVIE_LOOKUP_PATH = '/movie/lookup';

const NO_MOVIES: Movie[] = [];

function useMovies() {
  const { data, ...result } = useApiQuery<Movie[]>({
    path: MOVIES_PATH,
    queryOptions: { staleTime: 30 * 1000 },
  });

  return { ...result, isLoaded: !!data, movies: data ?? NO_MOVIES };
}

export function useToggleMovieMonitored() {
  const queryClient = useQueryClient();
  const [savingId, setSavingId] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  const toggleMonitored = useCallback(
    async (id: number, monitored: boolean) => {
      setSavingId(id);
      setError(null);

      try {
        await requestApi(`${MOVIES_PATH}/${id}`, {
          method: 'PUT',
          headers: apiHeaders(true),
          body: JSON.stringify({ monitored }),
        });

        queryClient.setQueryData<Movie[]>([MOVIES_PATH], (current) =>
          current?.map((m) => (m.id === id ? { ...m, monitored } : m))
        );
      } catch (e) {
        setError(e instanceof Error ? e.message : String(e));
      } finally {
        setSavingId(null);
      }
    },
    [queryClient]
  );

  return { savingId, error, toggleMonitored };
}

export default useMovies;
