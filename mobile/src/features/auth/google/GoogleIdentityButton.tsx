import Constants, { ExecutionEnvironment } from 'expo-constants';
import { useState } from 'react';
import { Platform } from 'react-native';
import { PrimaryButton } from '@/components/ui/PrimaryButton';
import { ApiError } from '@/services/api/api-error';
import { googleAuthApi } from './google-auth.api';

// The native Google module is not part of Expo Go; loading it there crashes the whole app at startup.
// It is required lazily and only in a development/standalone build.
const inExpoGo = Constants.executionEnvironment === ExecutionEnvironment.StoreClient;
type GoogleModule = typeof import('@react-native-google-signin/google-signin');
const loadGoogle = (): GoogleModule => require('@react-native-google-signin/google-signin') as GoogleModule;

interface Props {
  onCredential: (token: string) => Promise<void>;
  onError: (message: string) => void;
}

export function GoogleIdentityButton({ onCredential, onError }: Props) {
  const [busy, setBusy] = useState(false);

  async function handlePress() {
    if (busy) return;
    setBusy(true);
    onError('');
    const { GoogleSignin, isErrorWithCode, isSuccessResponse, statusCodes } = loadGoogle();
    try {
      const config = await googleAuthApi.config();
      if (!config.enabled || !config.clientId) {
        onError('Đăng nhập bằng Google hiện chưa khả dụng.');
        return;
      }

      GoogleSignin.configure({ webClientId: config.clientId });
      await GoogleSignin.hasPlayServices({ showPlayServicesUpdateDialog: true });
      const response = await GoogleSignin.signIn();
      if (!isSuccessResponse(response)) return;
      if (!response.data.idToken) {
        onError('Không thể đăng nhập bằng Google. Vui lòng thử lại.');
        return;
      }
      await onCredential(response.data.idToken);
    } catch (error) {
      if (isErrorWithCode(error) && error.code === statusCodes.SIGN_IN_CANCELLED) return;
      if (isErrorWithCode(error) && error.code === statusCodes.PLAY_SERVICES_NOT_AVAILABLE) {
        onError('Thiết bị cần Google Play Services để đăng nhập.');
      } else if (error instanceof ApiError) {
        onError(error.message);
      } else {
        onError('Không thể đăng nhập bằng Google. Vui lòng thử lại.');
      }
    } finally {
      setBusy(false);
    }
  }

  // Native Google sign-in needs the Android build; Expo Go and other platforms show no button.
  if (inExpoGo || Platform.OS !== 'android') return null;

  return <PrimaryButton
    label={busy ? 'Đang kết nối Google…' : 'Đăng nhập bằng Google'}
    onPress={() => void handlePress()}
    loading={busy}
    disabled={busy}
    testID="google-sign-in"
  />;
}
