namespace XUnity.AutoTranslator.Plugin.Core.Endpoints
{
   // All timestamps are milliseconds since the original change, independent of game time.
   internal sealed class AIsuStability
   {
      private string _last;
      private long _changed;
      private bool _typing;
      private readonly int _initialDelay, _typingDelay;

      internal AIsuStability( string initial, int delay, int typingDelay )
      {
         _last = initial;
         _initialDelay = delay;
         _typingDelay = typingDelay;
      }

      internal bool Ready( string text, long now )
      {
         if( text != _last )
         {
            _last = text;
            _typing = true;
            _changed = now;
            return false;
         }
         return now - _changed >= ( _typing ? _typingDelay : _initialDelay );
      }
   }
}
