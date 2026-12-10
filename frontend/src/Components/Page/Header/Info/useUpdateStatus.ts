import { useQueryClient } from '@tanstack/react-query';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';

export type UpdateChannel = 'production' | 'test';

export interface UpdateStatus {
  currentVersion: string;
  branch: string;
  channel: UpdateChannel;
  githubOwnerRepo: string;
  updateAutomatically: boolean;
  updateMechanism: string;
  packageUpdateMechanism: string;
  canInstall: boolean;
  lastChecked?: string;
  updateAvailable: boolean;
  latestVersion?: string;
  latestReleaseDate?: string;
  latestFileName?: string;
  latestChanges?: string[];
  releasesUrl: string;
  error?: string;
}

export interface UpdateSettings {
  channel: UpdateChannel;
  updateAutomatically: boolean;
  githubOwnerRepo: string;
}

const PATH = '/update/status';

export function useUpdateStatus() {
  return useApiQuery<UpdateStatus>({ path: PATH });
}

export function useCheckForUpdates() {
  const queryClient = useQueryClient();

  return useApiMutation<UpdateStatus, void>({
    path: `${PATH}/check`,
    method: 'POST',
    mutationOptions: {
      onSuccess: (data) => {
        queryClient.setQueryData([PATH], data);
      },
    },
  });
}

export function useSaveUpdateSettings() {
  const queryClient = useQueryClient();

  return useApiMutation<UpdateStatus, UpdateSettings>({
    path: `${PATH}/settings`,
    method: 'PUT',
    mutationOptions: {
      onSuccess: (data) => {
        queryClient.setQueryData([PATH], data);
        queryClient.invalidateQueries({ queryKey: ['/system/status'] });
      },
    },
  });
}
