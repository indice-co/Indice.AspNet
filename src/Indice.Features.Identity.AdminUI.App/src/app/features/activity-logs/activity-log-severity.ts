import { ActivityLogSeverity } from 'src/app/core/services/identity-api.service';
import { StatusTone } from 'src/app/ui/badges/badges';

export const ACTIVITY_LOG_SEVERITY_TONES: Record<ActivityLogSeverity, StatusTone> = {
  [ActivityLogSeverity.Low]: 'low',
  [ActivityLogSeverity.Medium]: 'medium',
  [ActivityLogSeverity.High]: 'high'
};
