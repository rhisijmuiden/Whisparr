import { useQueryClient } from '@tanstack/react-query';
import React, { useCallback, useEffect, useState } from 'react';
import Alert from 'Components/Alert';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { inputTypes, kinds } from 'Helpers/Props';
import SettingsToolbar from 'Settings/SettingsToolbar';
import { InputChanged } from 'typings/inputs';
import getErrorMessage from 'Utilities/Object/getErrorMessage';
import translate from 'Utilities/String/translate';
import Tpdb from './Tpdb';

interface MetadataSourceConfig {
  id: number;
  tpdbApiKey: string;
}

const PATH = '/config/metadatasource';

function MetadataSourceSettings() {
  const queryClient = useQueryClient();
  const { data, isFetching, error } = useApiQuery<MetadataSourceConfig>({
    path: PATH,
  });

  const [tpdbApiKey, setTpdbApiKey] = useState('');

  useEffect(() => {
    setTpdbApiKey(data?.tpdbApiKey ?? '');
  }, [data]);

  const hasPendingChanges = !!data && tpdbApiKey !== (data.tpdbApiKey ?? '');

  const {
    mutate,
    isPending: isSaving,
    error: saveError,
  } = useApiMutation<unknown, MetadataSourceConfig>({
    path: `${PATH}/1`,
    method: 'PUT',
    mutationOptions: {
      onSuccess: () => {
        queryClient.invalidateQueries({ queryKey: [PATH] });
        queryClient.invalidateQueries({ queryKey: ['/sitebrowse'] });
      },
    },
  });

  const handleInputChange = useCallback(({ value }: InputChanged<string>) => {
    setTpdbApiKey(value);
  }, []);

  const handleSavePress = useCallback(() => {
    mutate({ id: 1, tpdbApiKey: tpdbApiKey.trim() });
  }, [mutate, tpdbApiKey]);

  return (
    <PageContent title={translate('MetadataSourceSettings')}>
      <SettingsToolbar
        isSaving={isSaving}
        hasPendingChanges={hasPendingChanges}
        onSavePress={handleSavePress}
      />

      <PageContentBody>
        <Tpdb />

        {isFetching && !data ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>
        ) : null}

        {saveError ? (
          <Alert kind={kinds.DANGER}>{getErrorMessage(saveError)}</Alert>
        ) : null}

        {data ? (
          <Form id="metadataSourceSettings">
            <FormGroup>
              <FormLabel>{translate('TpdbApiKey')}</FormLabel>

              <FormInputGroup
                type={inputTypes.PASSWORD}
                name="tpdbApiKey"
                value={tpdbApiKey}
                helpText={translate('TpdbApiKeyHelpText')}
                helpLink="https://theporndb.net/user/api-tokens"
                onChange={handleInputChange}
              />
            </FormGroup>
          </Form>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default MetadataSourceSettings;
