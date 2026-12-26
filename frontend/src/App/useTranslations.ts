import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { setTranslations } from 'Utilities/String/translate';

interface TranslationsResponse {
  strings: Record<string, string>;
}

export function useTranslations() {
  const { data, ...result } = useApiQuery<TranslationsResponse>({
    path: '/localization',
    queryOptions: {
      staleTime: Infinity,
      gcTime: Infinity,
    },
  });

  // Not in an effect: the page is rendered as soon as the data is there, and a label that is
  // memoized in that first render would keep showing its key
  if (data) {
    setTranslations(data.strings);
  }

  return {
    ...result,
    data,
  };
}
